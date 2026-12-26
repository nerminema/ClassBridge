using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.Json;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// The student's side of a group: read lessons, hand in homework and take
// quizzes. Every call checks that the student is a paid-up member of the
// group the work belongs to, and nothing here returns a correct answer or
// another student's work.
public sealed class StudentWorkService
{
    // Slack for a slow network when an attempt is sent just at the deadline.
    internal static readonly TimeSpan Grace = TimeSpan.FromSeconds(15);

    private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;
    private readonly HomeworkFileStorage _files;
    private readonly NotificationService _notifications;
    private readonly ILogger<StudentWorkService> _logger;

    public StudentWorkService(
        IDbContextFactory<ApplicationDbContext> contextFactory,
        HomeworkFileStorage files,
        NotificationService notifications,
        ILogger<StudentWorkService> logger)
    {
        _contextFactory = contextFactory;
        _files = files;
        _notifications = notifications;
        _logger = logger;
    }

    // ---------------------------------------------------------------
    // Lessons
    // ---------------------------------------------------------------

    // Null when the lesson does not exist or the student may not see it.
    public async Task<StudentLessonView?> GetLessonAsync(
        ClaimsPrincipal user,
        int lessonId)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var lesson = await context.Lessons
            .AsNoTracking()
            .FirstOrDefaultAsync(item =>
                item.Id == lessonId &&
                !item.IsArchived);

        if (lesson is null ||
            await StudentAccess.ResolveAsync(
                context,
                user,
                lesson.WorkspaceId,
                lesson.GroupId) is null)
        {
            return null;
        }

        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
        var (price, unlocked) = await PriceAsync(context, lesson, userId);

        // A paid lesson shows its title and summary; the files wait for
        // the payment.
        if (!unlocked)
        {
            return new StudentLessonView
            {
                Id = lesson.Id,
                GroupId = lesson.GroupId ?? 0,
                Title = lesson.Title,
                Summary = lesson.Summary,
                CreatedAtUtc = lesson.CreatedAtUtc,
                PriceEgp = price,
                IsUnlocked = false,
                LockedMaterialCount = await context.LessonMaterials.CountAsync(item =>
                    item.LessonId == lessonId &&
                    item.IsPublished)
            };
        }

        var materials = await context.LessonMaterials
            .AsNoTracking()
            .Where(item =>
                item.LessonId == lessonId &&
                item.IsPublished)
            .OrderBy(item => item.UploadedAtUtc)
            .ThenBy(item => item.Id)
            .Select(item => new StudentMaterialItem
            {
                Id = item.Id,
                Title = item.Title,
                FileName = item.FileName,
                ContentType = item.ContentType,
                SizeBytes = item.SizeBytes,
                Qualities = item.Variants
                    .OrderByDescending(variant => variant.Height)
                    .Select(variant => variant.Label)
                    .ToList(),
                EbookId = context.Ebooks
                    .Where(ebook => ebook.MaterialId == item.Id &&
                                    ebook.IsPublished &&
                                    ebook.Status == EbookStatus.Ready)
                    .Select(ebook => (int?)ebook.Id)
                    .FirstOrDefault()
            })
            .ToListAsync();

        // The student's code in this workspace; their phone or email when
        // they have no code yet.
        var code = await context.Students
            .AsNoTracking()
            .Where(item => item.WorkspaceId == lesson.WorkspaceId && item.UserId == userId)
            .Select(item => item.StudentCode)
            .FirstOrDefaultAsync();

        if (string.IsNullOrWhiteSpace(code))
        {
            code = await context.Users
                .AsNoTracking()
                .Where(item => item.Id == userId)
                .Select(item => item.PhoneNumber ?? item.Email)
                .FirstOrDefaultAsync();
        }

        return new StudentLessonView
        {
            Id = lesson.Id,
            GroupId = lesson.GroupId ?? 0,
            Title = lesson.Title,
            Summary = lesson.Summary,
            CreatedAtUtc = lesson.CreatedAtUtc,
            PriceEgp = price,
            Materials = materials,
            WatermarkText = code?.Trim() ?? string.Empty
        };
    }

    // What the lesson costs on top of the group fee, and whether this
    // student may open its files (it is included, or they bought it).
    internal static async Task<(decimal Price, bool Unlocked)> PriceAsync(
        ApplicationDbContext context,
        Lesson lesson,
        string userId)
    {
        var group = lesson.GroupId is { } groupId
            ? await context.Groups
                .AsNoTracking()
                .Where(item => item.Id == groupId)
                .Select(item => new { item.BillingInterval, item.JoinFeeEgp })
                .FirstOrDefaultAsync()
            : null;

        var price = group is null
            ? 0m
            : LessonPricing.EffectivePrice(
                lesson.PriceEgp,
                group.BillingInterval,
                group.JoinFeeEgp);

        return (price, price <= 0 ||
            (await GroupBilling.BoughtLessonIdsAsync(context, userId, [lesson.Id])).Count > 0);
    }

    // ---------------------------------------------------------------
    // Homework
    // ---------------------------------------------------------------

    public async Task<StudentHomeworkView?> GetHomeworkAsync(
        ClaimsPrincipal user,
        int assignmentId)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var assignment = await FindAssignmentAsync(context, assignmentId);

        if (assignment is null)
        {
            return null;
        }

        var access = await StudentAccess.ResolveAsync(
            context,
            user,
            assignment.WorkspaceId,
            assignment.GroupId);

        if (access is null)
        {
            return null;
        }

        var submission = await context.HomeworkSubmissions
            .AsNoTracking()
            .Include(item => item.Files)
            .FirstOrDefaultAsync(item =>
                item.AssignmentId == assignmentId &&
                item.StudentId == access.StudentId);

        return BuildHomework(assignment, submission, DateTime.UtcNow);
    }

    // Hands in the homework, or replaces an earlier answer while the
    // teacher has not graded it yet. The answer is the text, the files, or
    // both. Earlier files stay only when listed in KeepFileIds.
    public async Task<StudentHomeworkView?> SubmitHomeworkAsync(
        ClaimsPrincipal user,
        int assignmentId,
        SubmitHomeworkRequest request,
        IReadOnlyList<HomeworkUpload>? uploads = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        uploads ??= [];

        var input = new SubmitHomeworkRequest
        {
            ResponseText = (request.ResponseText ?? string.Empty).Trim(),
            KeepFileIds = (request.KeepFileIds ?? []).Distinct().ToList()
        };

        Validator.ValidateObject(
            input,
            new ValidationContext(input),
            validateAllProperties: true);

        // Cheap checks first, before anything touches the disk.
        var checkedUploads = uploads
            .Select(upload => (Upload: upload,
                               Info: HomeworkFileStorage.Check(upload.FileName)))
            .ToList();

        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);

        var assignment = await FindAssignmentAsync(context, assignmentId);

        if (assignment is null)
        {
            return null;
        }

        var access = await StudentAccess.ResolveAsync(
            context,
            user,
            assignment.WorkspaceId,
            assignment.GroupId);

        if (access is null)
        {
            return null;
        }

        var submission = await context.HomeworkSubmissions
            .Include(item => item.Files)
            .FirstOrDefaultAsync(item =>
                item.AssignmentId == assignmentId &&
                item.StudentId == access.StudentId,
                cancellationToken);

        var now = DateTime.UtcNow;

        var reason = CannotSubmitReason(assignment, submission, now);

        if (reason is not null)
        {
            throw new ValidationException(reason);
        }

        // Only files that really belong to this submission can be kept.
        var existing = submission?.Files ?? [];
        var kept = existing
            .Where(file => input.KeepFileIds.Contains(file.Id))
            .ToList();
        var removed = existing.Except(kept).ToList();

        if (input.ResponseText.Length == 0 &&
            kept.Count + checkedUploads.Count == 0)
        {
            throw new ValidationException(
                "Write an answer or attach a file before submitting.");
        }

        if (kept.Count + checkedUploads.Count > HomeworkFileLimits.MaxFiles)
        {
            throw new ValidationException(
                $"You can attach at most {HomeworkFileLimits.MaxFiles} files.");
        }

        // Save the new files first. If anything fails they are deleted
        // again, so a failed submit leaves nothing behind.
        var saved = new List<HomeworkSubmissionFile>();

        try
        {
            foreach (var (upload, info) in checkedUploads)
            {
                var (storedName, size) = await _files.SaveAsync(
                    assignment.WorkspaceId,
                    info.Extension,
                    upload.Content,
                    cancellationToken);

                saved.Add(new HomeworkSubmissionFile
                {
                    WorkspaceId = assignment.WorkspaceId,
                    FileName = info.Name,
                    ContentType = info.ContentType,
                    SizeBytes = size,
                    StoredFileName = storedName,
                    UploadedAtUtc = now
                });
            }

            await ApplySubmissionAsync(
                context,
                assignment,
                access.StudentId,
                submission,
                input.ResponseText,
                saved,
                removed,
                now,
                cancellationToken);
        }
        catch
        {
            foreach (var file in saved)
            {
                _files.TryDelete(assignment.WorkspaceId, file.StoredFileName);
            }

            throw;
        }

        // The row is gone; a leftover file is harmless if this fails.
        foreach (var file in removed)
        {
            _files.TryDelete(assignment.WorkspaceId, file.StoredFileName);
        }

        var result = await context.HomeworkSubmissions
            .AsNoTracking()
            .Include(item => item.Files)
            .FirstAsync(item =>
                item.AssignmentId == assignmentId &&
                item.StudentId == access.StudentId,
                cancellationToken);

        return BuildHomework(assignment, result, now);
    }

    private static async Task ApplySubmissionAsync(
        ApplicationDbContext context,
        Assignment assignment,
        int studentId,
        HomeworkSubmission? submission,
        string responseText,
        List<HomeworkSubmissionFile> added,
        List<HomeworkSubmissionFile> removed,
        DateTime now,
        CancellationToken cancellationToken)
    {
        if (submission is null)
        {
            submission = new HomeworkSubmission
            {
                WorkspaceId = assignment.WorkspaceId,
                AssignmentId = assignment.Id,
                StudentId = studentId,
                CreatedAtUtc = now
            };

            context.HomeworkSubmissions.Add(submission);
        }
        else
        {
            submission.UpdatedAtUtc = now;
        }

        // A new answer counts as handed in now, so it is late if the
        // deadline passed in the meantime.
        submission.GoogleResponseKey = null;
        submission.ResponseText = responseText;
        submission.SubmittedAtUtc = now;

        foreach (var file in removed)
        {
            submission.Files.Remove(file);
            context.HomeworkSubmissionFiles.Remove(file);
        }

        foreach (var file in added)
        {
            submission.Files.Add(file);
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Two clicks at once: the second one lost the unique index.
            throw new ValidationException(
                "Your answer could not be saved. Please try again.");
        }
    }

    // A student opens one of their own attached files. Null when the file
    // is not theirs, the group is not paid up, or the file is gone.
    public async Task<MaterialDownload?> OpenHomeworkFileAsync(
        ClaimsPrincipal user,
        int fileId)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var file = await context.HomeworkSubmissionFiles
            .AsNoTracking()
            .Where(item => item.Id == fileId)
            .Select(item => new
            {
                item.WorkspaceId,
                item.StoredFileName,
                item.FileName,
                item.ContentType,
                item.Submission.StudentId,
                GroupId = item.Submission.Assignment.GroupId
            })
            .FirstOrDefaultAsync();

        if (file is null)
        {
            return null;
        }

        var access = await StudentAccess.ResolveAsync(
            context,
            user,
            file.WorkspaceId,
            file.GroupId);

        if (access is null || access.StudentId != file.StudentId)
        {
            return null;
        }

        var stream = _files.Open(file.WorkspaceId, file.StoredFileName);

        return stream is null
            ? null
            : new MaterialDownload(stream, file.FileName, file.ContentType);
    }

    private static Task<Assignment?> FindAssignmentAsync(
        ApplicationDbContext context,
        int assignmentId)
    {
        return context.Assignments
            .AsNoTracking()
            .Include(item => item.Materials)
            .FirstOrDefaultAsync(item =>
                item.Id == assignmentId &&
                item.IsPublished &&
                !item.IsArchived);
    }

    private static string? CannotSubmitReason(
        Assignment assignment,
        HomeworkSubmission? submission,
        DateTime now)
    {
        if (assignment.EbookId is not null)
        {
            return "This homework is done in the interactive ebook.";
        }

        if (submission?.GradedAtUtc is not null)
        {
            return "This homework was already graded, so it can no " +
                   "longer be changed.";
        }

        if (now > assignment.DueAtUtc && !assignment.AllowLateSubmissions)
        {
            return "The deadline has passed and late work is not accepted.";
        }

        return null;
    }

    private static StudentHomeworkView BuildHomework(
        Assignment assignment,
        HomeworkSubmission? submission,
        DateTime now)
    {
        var reason = CannotSubmitReason(assignment, submission, now);
        var published = submission?.PublishedAtUtc is not null;

        return new StudentHomeworkView
        {
            Id = assignment.Id,
            GroupId = assignment.GroupId ?? 0,
            Title = assignment.Title,
            Instructions = assignment.Instructions,
            EbookId = assignment.EbookId,
            DueAtUtc = assignment.DueAtUtc,
            MaxScore = assignment.MaxScore,
            AllowLateSubmissions = assignment.AllowLateSubmissions,
            LatePenaltyPercent = assignment.LatePenaltyPercent,
            Materials = assignment.Materials
                .OrderBy(material => material.UploadedAtUtc)
                .ThenBy(material => material.Id)
                .Select(material => new AssignmentMaterialItem
                {
                    Id = material.Id,
                    Title = material.Title,
                    FileName = material.FileName,
                    SizeBytes = material.SizeBytes
                })
                .ToList(),
            IsPastDue = now > assignment.DueAtUtc,
            CanSubmit = reason is null,
            CannotSubmitReason = reason,
            MyResponse = submission?.ResponseText,
            MyFiles = (submission?.Files ?? [])
                .OrderBy(file => file.Id)
                .Select(file => new HomeworkFileInfo
                {
                    Id = file.Id,
                    FileName = file.FileName,
                    ContentType = file.ContentType,
                    SizeBytes = file.SizeBytes
                })
                .ToList(),
            SubmittedAtUtc = submission?.SubmittedAtUtc,
            WasLate = submission is not null &&
                      submission.SubmittedAtUtc > assignment.DueAtUtc,

            // The grade stays hidden until the teacher publishes it.
            GradePublished = published,
            Score = published ? submission!.Score : null,
            Feedback = published ? submission!.TeacherFeedback : null
        };
    }

    // ---------------------------------------------------------------
    // Quizzes
    // ---------------------------------------------------------------

    public async Task<StudentQuizView?> GetQuizAsync(
        ClaimsPrincipal user,
        int quizId)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var quiz = await FindQuizAsync(context, quizId);

        if (quiz is null)
        {
            return null;
        }

        var access = await StudentAccess.ResolveAsync(
            context,
            user,
            quiz.WorkspaceId,
            quiz.GroupId);

        if (access is null)
        {
            return null;
        }

        var questions = await LoadQuestionsAsync(context, quizId);
        var attempts = await LoadAttemptsAsync(context, quizId, access.StudentId);
        var now = DateTime.UtcNow;

        await FinalizeExpiredAsync(context, attempts, quiz, questions, now);

        var inProgress = attempts.FirstOrDefault(attempt =>
            attempt.Status == AttemptStatus.InProgress);

        var reason = inProgress is null
            ? CannotStartReason(quiz, questions.Count, attempts, now)
            : null;

        // Results show up by themselves once the quiz has closed.
        var closed = now >= quiz.AvailableUntilUtc;

        return new StudentQuizView
        {
            Id = quiz.Id,
            GroupId = quiz.GroupId ?? 0,
            Title = quiz.Title,
            Description = quiz.Description,
            AvailableFromUtc = quiz.AvailableFromUtc,
            AvailableUntilUtc = quiz.AvailableUntilUtc,
            DurationMinutes = quiz.DurationMinutes,
            MaxAttempts = quiz.MaxAttempts,
            PassingPercent = quiz.PassingPercent,
            QuestionCount = questions.Count,
            TotalPoints = questions.Sum(question => question.Points),
            CanStart = reason is null,
            CannotStartReason = reason,
            InProgressAttemptId = inProgress?.Id,
            Attempts = attempts
                .OrderByDescending(attempt => attempt.AttemptNumber)
                .Select(attempt => ToSummary(attempt, closed))
                .ToList(),
            Leaves = attempts.Sum(attempt => attempt.LeaveCount),
            // An open attempt keeps the rule it started with.
            CameraRequired = inProgress?.CameraRequired ?? quiz.CameraRequired
        };
    }

    // Starts a new attempt, or returns the one that is still open.
    public async Task<StudentAttemptView?> StartAttemptAsync(
        ClaimsPrincipal user,
        int quizId)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var quiz = await FindQuizAsync(context, quizId);

        if (quiz is null)
        {
            return null;
        }

        var access = await StudentAccess.ResolveAsync(
            context,
            user,
            quiz.WorkspaceId,
            quiz.GroupId);

        if (access is null)
        {
            return null;
        }

        var questions = await LoadQuestionsAsync(context, quizId);
        var attempts = await LoadAttemptsAsync(context, quizId, access.StudentId);
        var now = DateTime.UtcNow;

        await FinalizeExpiredAsync(context, attempts, quiz, questions, now);

        var attempt = attempts.FirstOrDefault(item =>
            item.Status == AttemptStatus.InProgress);

        if (attempt is not null)
        {
            return await WithLeavesAsync(context, user, attempt,
                BuildAttempt(attempt, quiz, questions, now));
        }

        var reason = CannotStartReason(quiz, questions.Count, attempts, now);

        if (reason is not null)
        {
            throw new ValidationException(reason);
        }

        attempt = new QuizAttempt
        {
            WorkspaceId = quiz.WorkspaceId,
            QuizId = quiz.Id,
            StudentId = access.StudentId,
            AttemptNumber = attempts.Count == 0
                ? 1
                : attempts.Max(item => item.AttemptNumber) + 1,
            Status = AttemptStatus.InProgress,
            StartedAtUtc = now,

            // Copied now, so later edits to the quiz leave this attempt alone.
            MaxScore = questions.Sum(question => question.Points),
            PassingPercent = quiz.PassingPercent,
            CameraRequired = quiz.CameraRequired,
            CreatedAtUtc = now
        };

        context.QuizAttempts.Add(attempt);

        try
        {
            await context.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // Two clicks at once took the same attempt number.
            throw new ValidationException(
                "The quiz could not be started. Please try again.");
        }

        return await WithLeavesAsync(context, user, attempt,
            BuildAttempt(attempt, quiz, questions, now));
    }

    public async Task<StudentAttemptView?> GetAttemptAsync(
        ClaimsPrincipal user,
        int attemptId)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var loaded = await LoadAttemptAsync(context, user, attemptId);

        if (loaded is null)
        {
            return null;
        }

        var (attempt, quiz, questions) = loaded.Value;
        var now = DateTime.UtcNow;

        await FinalizeExpiredAsync(context, [attempt], quiz, questions, now);

        return await WithLeavesAsync(context, user, attempt,
            BuildAttempt(attempt, quiz, questions, now));
    }

    // Saves the answers so far. False when the attempt is not found.
    public async Task<bool> SaveAnswersAsync(
        ClaimsPrincipal user,
        int attemptId,
        SaveAttemptAnswersRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var loaded = await LoadAttemptAsync(context, user, attemptId);

        if (loaded is null)
        {
            return false;
        }

        var (attempt, quiz, questions) = loaded.Value;
        var now = DateTime.UtcNow;

        if (attempt.Status != AttemptStatus.InProgress)
        {
            throw new ValidationException(
                "This attempt was already submitted.");
        }

        if (await FinalizeExpiredAsync(context, [attempt], quiz, questions, now))
        {
            throw new ValidationException(
                "Time is up. Your saved answers were submitted.");
        }

        ApplyAnswers(context, attempt, questions, request);

        attempt.UpdatedAtUtc = now;
        await context.SaveChangesAsync();

        return true;
    }

    // Final answers in, attempt closed and marked. Null when not found.
    public async Task<StudentAttemptSummary?> SubmitAttemptAsync(
        ClaimsPrincipal user,
        int attemptId,
        SaveAttemptAnswersRequest? request)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var loaded = await LoadAttemptAsync(context, user, attemptId);

        if (loaded is null)
        {
            return null;
        }

        var (attempt, quiz, questions) = loaded.Value;
        var now = DateTime.UtcNow;

        if (attempt.Status != AttemptStatus.InProgress)
        {
            throw new ValidationException(
                "This attempt was already submitted.");
        }

        var deadline = DeadlineOf(attempt.StartedAtUtc, quiz);

        // Answers that arrive after the deadline (and the grace) are
        // ignored: only what was saved in time counts.
        if (request is not null && now <= deadline + Grace)
        {
            ApplyAnswers(context, attempt, questions, request);
        }

        CloseAttempt(attempt, questions, now < deadline ? now : deadline, now, quiz.Marking);

        await context.SaveChangesAsync();

        return ToSummary(attempt, now >= quiz.AvailableUntilUtc);
    }

    // ---- leaving the quiz ----

    // cb-exam.js reports the student leaving a running quiz (another tab,
    // app, window or page) and coming back. The first departure from a quiz
    // is a warning; the next one flags the attempt and the student's profile
    // and tells the teacher and the parent. Null when not found.
    public async Task<QuizAwayState?> ReportAwayAsync(
        ClaimsPrincipal user,
        int attemptId,
        QuizAwayReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var loaded = await LoadAttemptAsync(context, user, attemptId);

        if (loaded is null)
        {
            return null;
        }

        var (attempt, quiz, _) = loaded.Value;
        var now = DateTime.UtcNow;
        var awayMs = Math.Clamp(report.AwayMs, 0, 86_400_000);

        // Only a departure that began while the attempt was running counts.
        // Time may have run out before the student came back.
        var ended = attempt.SubmittedAtUtc ??
                    DeadlineOf(attempt.StartedAtUtc, quiz) + Grace;

        // The return from a departure already counted may be short. A report
        // without a key names no departure.
        if (report.Key > 0 &&
            (awayMs >= QuizLeaves.MinAwayMs || attempt.LastLeaveKey == report.Key) &&
            now.AddMilliseconds(-awayMs) < ended)
        {
            await RecordAwayAsync(
                context, attempt.Id, report.Key, awayMs, report.Returned, now);
            await context.Entry(attempt).ReloadAsync();
        }

        var leaves = await LeavesAsync(context, attempt);

        if (attempt.FlaggedAtUtc is null &&
            attempt.LeaveCount > 0 &&
            leaves >= QuizLeaves.FlagAt)
        {
            await FlagAsync(context, attempt, quiz, now);
        }

        return new QuizAwayState
        {
            Leaves = leaves,
            Flagged = attempt.FlaggedAtUtc is not null
        };
    }

    // The key keeps the second report of one departure, and any retry, from
    // counting it again. The database does the counting, because the two
    // reports of one departure can arrive together.
    private static async Task RecordAwayAsync(
        ApplicationDbContext context,
        int attemptId,
        long key,
        int awayMs,
        bool returned,
        DateTime now)
    {
        var since = now.AddMilliseconds(-awayMs);

        await context.QuizAttempts
            .Where(item => item.Id == attemptId && item.LastLeaveKey != key)
            .ExecuteUpdateAsync(set => set
                .SetProperty(item => item.LeaveCount, item => item.LeaveCount + 1)
                .SetProperty(item => item.LastLeaveKey, key)
                .SetProperty(item => item.AwaySinceUtc, since));

        if (!returned)
        {
            return;
        }

        var seconds = (int)Math.Round(awayMs / 1000d);

        await context.QuizAttempts
            .Where(item => item.Id == attemptId &&
                           item.LastLeaveKey == key &&
                           item.AwaySinceUtc != null)
            .ExecuteUpdateAsync(set => set
                .SetProperty(item => item.AwaySeconds, item => item.AwaySeconds + seconds)
                .SetProperty(item => item.AwaySinceUtc, (DateTime?)null));
    }

    // All the student's departures from this quiz, so a retake does not
    // bring a fresh warning.
    private static Task<int> LeavesAsync(
        ApplicationDbContext context,
        QuizAttempt attempt) =>
        context.QuizAttempts
            .Where(item =>
                item.QuizId == attempt.QuizId &&
                item.StudentId == attempt.StudentId)
            .SumAsync(item => item.LeaveCount);

    private static Task<string?> ParentOfAsync(
        ApplicationDbContext context,
        string? studentUserId) =>
        context.Users
            .AsNoTracking()
            .Where(item => item.Id == studentUserId &&
                           item.ParentUserId != null &&
                           item.ParentLinkStatus == ParentLinks.Confirmed)
            .Select(item => item.ParentUserId)
            .FirstOrDefaultAsync();

    private static async Task<StudentAttemptView> WithLeavesAsync(
        ApplicationDbContext context,
        ClaimsPrincipal user,
        QuizAttempt attempt,
        StudentAttemptView view)
    {
        view.Leaves = await LeavesAsync(context, attempt);
        view.ParentLinked = await ParentOfAsync(
            context, user.FindFirstValue(ClaimTypes.NameIdentifier)) is not null;

        return view;
    }

    private async Task FlagAsync(
        ApplicationDbContext context,
        QuizAttempt attempt,
        Quiz quiz,
        DateTime now)
    {
        // Only one report raises the flag, so nobody is told twice.
        var raised = await context.QuizAttempts
            .Where(item => item.Id == attempt.Id && item.FlaggedAtUtc == null)
            .ExecuteUpdateAsync(set =>
                set.SetProperty(item => item.FlaggedAtUtc, now));

        attempt.FlaggedAtUtc = now;

        if (raised == 0)
        {
            return;
        }

        await context.Students
            .Where(item => item.Id == attempt.StudentId && item.FlaggedAtUtc == null)
            .ExecuteUpdateAsync(set =>
                set.SetProperty(item => item.FlaggedAtUtc, now));

        var student = await context.Students
            .AsNoTracking()
            .Where(item => item.Id == attempt.StudentId)
            .Select(item => new { item.FullName, item.UserId })
            .FirstAsync();

        var teacherId = await context.Workspaces
            .AsNoTracking()
            .Where(item => item.Id == attempt.WorkspaceId)
            .Select(item => item.OwnerUserId)
            .FirstOrDefaultAsync();

        await TellAsync(attempt.WorkspaceId, teacherId,
            "Quiz attempt flagged for cheating",
            $"{student.FullName} left the quiz \"{quiz.Title}\" more than once. The attempt and the student's profile are flagged.",
            $"/attempts/{attempt.Id}/review");

        await TellAsync(attempt.WorkspaceId,
            await ParentOfAsync(context, student.UserId),
            "Your child's quiz was flagged",
            $"{student.FullName} left the quiz \"{quiz.Title}\" more than once, so the attempt was flagged for cheating. The teacher has been told.",
            "/parent/quizzes");
    }

    // A notification that cannot be sent must not get in the quiz's way.
    private async Task TellAsync(
        int workspaceId,
        string? userId,
        string title,
        string message,
        string link)
    {
        if (string.IsNullOrEmpty(userId))
        {
            return;
        }

        try
        {
            await _notifications.CreateAsync(
                workspaceId, userId, NotificationType.StudentAlert,
                title, message, link);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Could not send a quiz flag notification");
        }
    }

    // ---- quiz rules ----

    private static Task<Quiz?> FindQuizAsync(
        ApplicationDbContext context,
        int quizId)
    {
        return context.Quizzes
            .AsNoTracking()
            .FirstOrDefaultAsync(item =>
                item.Id == quizId &&
                item.IsPublished &&
                !item.IsArchived);
    }

    private static Task<List<QuizQuestion>> LoadQuestionsAsync(
        ApplicationDbContext context,
        int quizId)
    {
        return context.QuizQuestions
            .AsNoTracking()
            .Include(question => question.Options)
            .Where(question => question.QuizId == quizId)
            .OrderBy(question => question.SortOrder)
            .ThenBy(question => question.Id)
            .ToListAsync();
    }

    private static Task<List<QuizAttempt>> LoadAttemptsAsync(
        ApplicationDbContext context,
        int quizId,
        int studentId)
    {
        return context.QuizAttempts
            .Include(attempt => attempt.Answers)
            .Where(attempt =>
                attempt.QuizId == quizId &&
                attempt.StudentId == studentId)
            .OrderBy(attempt => attempt.AttemptNumber)
            .ToListAsync();
    }

    // The attempt, its quiz and the quiz's questions, only when the
    // attempt belongs to the signed-in student.
    private static async Task<(QuizAttempt, Quiz, List<QuizQuestion>)?>
        LoadAttemptAsync(
            ApplicationDbContext context,
            ClaimsPrincipal user,
            int attemptId)
    {
        var attempt = await context.QuizAttempts
            .Include(item => item.Answers)
            .FirstOrDefaultAsync(item => item.Id == attemptId);

        if (attempt is null)
        {
            return null;
        }

        var quiz = await context.Quizzes
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == attempt.QuizId);

        if (quiz is null)
        {
            return null;
        }

        var access = await StudentAccess.ResolveAsync(
            context,
            user,
            attempt.WorkspaceId,
            quiz.GroupId);

        if (access is null || access.StudentId != attempt.StudentId)
        {
            return null;
        }

        var questions = await LoadQuestionsAsync(context, quiz.Id);

        return (attempt, quiz, questions);
    }

    // Why a new attempt cannot start, or null when it can.
    private static string? CannotStartReason(
        Quiz quiz,
        int questionCount,
        List<QuizAttempt> attempts,
        DateTime now)
    {
        if (now < quiz.AvailableFromUtc)
        {
            return "This quiz is not open yet.";
        }

        if (now >= quiz.AvailableUntilUtc)
        {
            return "This quiz is closed.";
        }

        if (questionCount == 0)
        {
            return "This quiz has no questions yet.";
        }

        return RetakeBlockReason(attempts, quiz.MaxAttempts);
    }

    // A retake is an entitlement, not a running attempt. Only StartAttemptAsync
    // consumes it. Never infer a result from an unpublished score.
    internal static string? RetakeBlockReason(List<QuizAttempt> attempts, int? limit)
    {
        if (attempts.Count == 0) return null;

        var waiting = false;
        foreach (var attempt in attempts)
        {
            var passed = ToSummary(attempt, quizClosed: false).Passed;
            if (passed == true) return "You have already passed this quiz.";
            if (passed is null) waiting = true;
        }

        if (waiting)
            return "Waiting for your published result before another attempt.";

        if (limit is { } max && attempts.Count >= max)
        {
            return max == 1
                ? "You have already taken this quiz."
                : $"You have used all {max} attempts.";
        }

        return null;
    }

    // Time runs out at the end of the duration or when the quiz closes,
    // whichever comes first.
    internal static DateTime DeadlineOf(DateTime startedAtUtc, Quiz quiz)
    {
        var byDuration = quiz.DurationMinutes > 0
            ? startedAtUtc.AddMinutes(quiz.DurationMinutes)
            : DateTime.MaxValue;

        return byDuration < quiz.AvailableUntilUtc
            ? byDuration
            : quiz.AvailableUntilUtc;
    }

    // A student who closed the tab and never came back: submit what they
    // had saved once the time is up. True when something was submitted.
    private static async Task<bool> FinalizeExpiredAsync(
        ApplicationDbContext context,
        List<QuizAttempt> attempts,
        Quiz quiz,
        List<QuizQuestion> questions,
        DateTime now)
    {
        var changed = false;

        foreach (var attempt in attempts.Where(item =>
                     item.Status == AttemptStatus.InProgress))
        {
            var deadline = DeadlineOf(attempt.StartedAtUtc, quiz);

            if (now > deadline + Grace)
            {
                CloseAttempt(attempt, questions, deadline, now, quiz.Marking);
                changed = true;
            }
        }

        if (changed)
        {
            await context.SaveChangesAsync();
        }

        return changed;
    }

    // Closes the attempt and marks what a computer can mark: all or nothing
    // per question, written answers by their includes. On a teacher-marked
    // quiz, written answers without includes wait for the teacher; on an
    // automatic one nothing waits, and AutoOnSubmit publishes at once.
    internal static void CloseAttempt(
        QuizAttempt attempt,
        List<QuizQuestion> questions,
        DateTime submittedAtUtc,
        DateTime now,
        QuizMarking marking = QuizMarking.Teacher)
    {
        var automatic = marking != QuizMarking.Teacher;
        decimal total = 0;
        var needsMarking = false;

        foreach (var question in questions)
        {
            var answer = attempt.Answers.FirstOrDefault(item =>
                item.QuestionId == question.Id);

            if (answer is null)
            {
                continue; // Not answered: zero.
            }

            var data = ReadAnswer(answer.AnswerJson);

            if (question.Type == QuestionType.Written)
            {
                // A share of the marks for each "include:" found; without
                // include lines it waits for the teacher.
                if (AttemptReviewService.AutoScoreWritten(question, data, automatic)
                    is { } written)
                {
                    answer.PointsAwarded = written;
                    total += written;
                }
                else
                {
                    needsMarking = true;
                }

                continue;
            }

            answer.PointsAwarded = AttemptReviewService.AutoScore(
                question,
                data);

            total += answer.PointsAwarded.Value;
        }

        attempt.SubmittedAtUtc = submittedAtUtc;
        attempt.UpdatedAtUtc = now;

        // Still away when it closed: the time away ends there.
        if (attempt.AwaySinceUtc is { } since)
        {
            attempt.AwaySeconds += (int)Math.Max(0, (submittedAtUtc - since).TotalSeconds);
            attempt.AwaySinceUtc = null;
        }

        if (needsMarking)
        {
            attempt.Status = AttemptStatus.AwaitingMarking;
            return;
        }

        attempt.Status = AttemptStatus.Graded;
        attempt.Score = total;
        attempt.GradedAtUtc = now;

        // The student sees the result straight away.
        if (marking == QuizMarking.AutoOnSubmit)
        {
            attempt.PublishedAtUtc ??= now;
        }
    }

    // ---- answers ----

    private static void ApplyAnswers(
        ApplicationDbContext context,
        QuizAttempt attempt,
        List<QuizQuestion> questions,
        SaveAttemptAnswersRequest request)
    {
        foreach (var input in request.Answers ?? [])
        {
            var question = questions.FirstOrDefault(item =>
                item.Id == input.QuestionId)
                ?? throw new ValidationException(
                    "An answer does not belong to this quiz.");

            var data = Sanitize(question, input.Data ?? new QuizAnswerData());

            var existing = attempt.Answers.FirstOrDefault(item =>
                item.QuestionId == question.Id);

            if (IsEmpty(question, data))
            {
                if (existing is not null)
                {
                    attempt.Answers.Remove(existing);
                    context.QuizAttemptAnswers.Remove(existing);
                }

                continue;
            }

            var json = JsonSerializer.Serialize(data, JsonSerializerOptions.Web);

            if (json.Length > 8000)
            {
                throw new ValidationException("An answer is too long.");
            }

            if (existing is null)
            {
                attempt.Answers.Add(new QuizAttemptAnswer
                {
                    QuestionId = question.Id,
                    AnswerJson = json
                });
            }
            else
            {
                existing.AnswerJson = json;
            }
        }
    }

    // Keeps only what makes sense for this question, so a made-up option
    // id or a huge text never reaches the database.
    private static QuizAnswerData Sanitize(
        QuizQuestion question,
        QuizAnswerData data)
    {
        var optionIds = question.Options.Select(option => option.Id).ToHashSet();
        var result = new QuizAnswerData { OptionIds = [], Matches = [], Order = [] };

        switch (question.Type)
        {
            case QuestionType.SingleChoice:
            case QuestionType.TrueFalse:
                result.OptionIds = (data.OptionIds ?? [])
                    .Where(optionIds.Contains)
                    .Distinct()
                    .Take(1)
                    .ToList();
                break;

            case QuestionType.MultipleChoice:
                result.OptionIds = (data.OptionIds ?? [])
                    .Where(optionIds.Contains)
                    .Distinct()
                    .ToList();
                break;

            case QuestionType.FillBlank:
            case QuestionType.Written:
                var text = (data.Text ?? string.Empty).Trim();

                if (text.Length > 4000)
                {
                    throw new ValidationException(
                        "An answer cannot exceed 4000 characters.");
                }

                result.Text = text.Length == 0 ? null : text;
                break;

            case QuestionType.Matching:
                foreach (var pair in data.Matches ?? [])
                {
                    var value = (pair.Value ?? string.Empty).Trim();

                    if (optionIds.Contains(pair.Key) &&
                        value.Length is > 0 and <= 300)
                    {
                        result.Matches[pair.Key] = value;
                    }
                }

                break;

            case QuestionType.Ordering:
                result.Order = (data.Order ?? [])
                    .Where(optionIds.Contains)
                    .Distinct()
                    .ToList();
                break;
        }

        return result;
    }

    private static bool IsEmpty(QuizQuestion question, QuizAnswerData data) =>
        question.Type switch
        {
            QuestionType.FillBlank or QuestionType.Written =>
                string.IsNullOrWhiteSpace(data.Text),
            QuestionType.Matching => data.Matches.Count == 0,
            QuestionType.Ordering => data.Order.Count == 0,
            _ => data.OptionIds.Count == 0
        };

    private static QuizAnswerData ReadAnswer(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<QuizAnswerData>(
                       json,
                       JsonSerializerOptions.Web)
                   ?? new QuizAnswerData();
        }
        catch (JsonException)
        {
            return new QuizAnswerData();
        }
    }

    // ---- views ----

    private static StudentAttemptView BuildAttempt(
        QuizAttempt attempt,
        Quiz quiz,
        List<QuizQuestion> questions,
        DateTime now)
    {
        var view = new StudentAttemptView
        {
            AttemptId = attempt.Id,
            QuizId = quiz.Id,
            GroupId = quiz.GroupId ?? 0,
            QuizTitle = quiz.Title,
            AttemptNumber = attempt.AttemptNumber,
            Status = attempt.Status,
            StartedAtUtc = attempt.StartedAtUtc,
            DeadlineUtc = DeadlineOf(attempt.StartedAtUtc, quiz),
            ServerNowUtc = now,
            Flagged = attempt.FlaggedAtUtc is not null,
            CameraRequired = attempt.CameraRequired
        };

        // A submitted attempt shows no questions.
        if (attempt.Status != AttemptStatus.InProgress)
        {
            return view;
        }

        foreach (var question in questions)
        {
            view.Questions.Add(BuildQuestion(attempt, question));
        }

        return view;
    }

    private static StudentQuestion BuildQuestion(
        QuizAttempt attempt,
        QuizQuestion question)
    {
        var result = new StudentQuestion
        {
            Id = question.Id,
            Type = question.Type,
            Text = question.Text,
            Points = question.Points
        };

        var options = question.Options
            .OrderBy(option => option.SortOrder)
            .ThenBy(option => option.Id)
            .ToList();

        switch (question.Type)
        {
            case QuestionType.SingleChoice:
            case QuestionType.MultipleChoice:
            case QuestionType.TrueFalse:
                result.Options = options.Select(ToOption).ToList();
                break;

            case QuestionType.Matching:
                result.Options = options.Select(ToOption).ToList();

                // The right-hand texts on their own, A-Z, so the order
                // does not give the pairs away.
                result.MatchChoices = options
                    .Select(option => option.MatchText ?? string.Empty)
                    .Where(text => text.Length > 0)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(text => text, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                break;

            case QuestionType.Ordering:
                // Correct positions are SortOrder, so never send that
                // order. The shuffle is the same every time for one attempt.
                result.Options = options
                    .OrderBy(option => unchecked(
                        (attempt.Id * 73856093) ^ (option.Id * 19349663)))
                    .Select(ToOption)
                    .ToList();
                break;
        }

        var saved = attempt.Answers.FirstOrDefault(answer =>
            answer.QuestionId == question.Id);

        if (saved is not null)
        {
            result.Answer = ReadAnswer(saved.AnswerJson);
        }

        return result;
    }

    private static StudentQuestionOption ToOption(QuizQuestionOption option) =>
        new() { Id = option.Id, Text = option.Text };

    private static StudentAttemptSummary ToSummary(
        QuizAttempt attempt,
        bool quizClosed)
    {
        // The result stays hidden until the teacher publishes it, or until
        // the quiz closes (the background worker then stores the same).
        var published = attempt.PublishedAtUtc is not null ||
                        (quizClosed && attempt.Status == AttemptStatus.Graded);

        bool? passed = null;

        if (published &&
            attempt.Status == AttemptStatus.Graded &&
            attempt.Score is { } score &&
            attempt.MaxScore > 0)
        {
            passed = Math.Round(score / attempt.MaxScore * 100, 1) >=
                     attempt.PassingPercent;
        }

        return new StudentAttemptSummary
        {
            AttemptId = attempt.Id,
            QuizId = attempt.QuizId,
            AttemptNumber = attempt.AttemptNumber,
            Status = attempt.Status,
            StartedAtUtc = attempt.StartedAtUtc,
            SubmittedAtUtc = attempt.SubmittedAtUtc,
            MaxScore = attempt.MaxScore,
            ResultPublished = published,
            Score = published ? attempt.Score : null,
            Passed = passed,
            Flagged = attempt.FlaggedAtUtc is not null
        };
    }
}
