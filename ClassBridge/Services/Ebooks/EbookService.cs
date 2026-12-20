using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services.Ebooks;

public sealed record EbookImage(Stream Content, string ContentType);

// Interactive ebooks made from PDF materials: what the teacher edits, what
// students fill in, and how it is marked. Students only ever receive page
// pictures and field positions, never the PDF or the answer keys.
public sealed class EbookService(
    IDbContextFactory<ApplicationDbContext> contextFactory,
    DbFileStore files,
    EbookAiMarker aiMarker)
{
    private const int MaxAnswerLength = 2000;

    // ---------------------------------------------------------------
    // Teacher
    // ---------------------------------------------------------------

    // Starts (or restarts, after a failure) the conversion of a PDF
    // material. Returns the ebook id.
    public async Task<int> CreateAsync(ClaimsPrincipal user, int materialId)
    {
        await using var context = await contextFactory.CreateDbContextAsync();

        var material = await context.LessonMaterials
            .FirstOrDefaultAsync(item => item.Id == materialId)
            ?? throw new ValidationException("Material not found.");

        var scope = await StaffAccess.ForLessonAsync(context, user, material.LessonId);

        if (material.WorkspaceId != scope.WorkspaceId)
        {
            throw new UnauthorizedAccessException();
        }

        var isPdf = material.ContentType.Equals("application/pdf", StringComparison.OrdinalIgnoreCase) ||
                    material.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);

        if (!isPdf)
        {
            throw new ValidationException("Only PDF files can be made interactive.");
        }

        var ebook = await context.Ebooks
            .FirstOrDefaultAsync(item => item.MaterialId == materialId);

        if (ebook is null)
        {
            ebook = new Ebook
            {
                WorkspaceId = material.WorkspaceId,
                MaterialId = material.Id
            };

            context.Ebooks.Add(ebook);
        }
        else if (ebook.Status == EbookStatus.Failed)
        {
            ebook.Status = EbookStatus.Processing;
            ebook.ErrorMessage = null;
        }

        await context.SaveChangesAsync();

        return ebook.Id;
    }

    public async Task<EbookEditorView?> GetEditorAsync(ClaimsPrincipal user, int ebookId)
    {
        await using var context = await contextFactory.CreateDbContextAsync();

        var ebook = await FindForStaffAsync(context, user, ebookId, track: false);

        if (ebook is null)
        {
            return null;
        }

        var pages = await context.EbookPages
            .AsNoTracking()
            .Include(page => page.Fields)
            .Where(page => page.EbookId == ebookId)
            .OrderBy(page => page.PageNumber)
            .ToListAsync();

        var fields = pages.SelectMany(page => page.Fields).ToList();

        return new EbookEditorView
        {
            Id = ebook.Id,
            MaterialId = ebook.MaterialId,
            LessonId = ebook.Material.LessonId,
            Title = ebook.Material.Title,
            Status = ebook.Status.ToString(),
            Error = ebook.ErrorMessage,
            IsPublished = ebook.IsPublished,
            AttemptCount = await context.EbookAttempts.CountAsync(a =>
                a.EbookId == ebookId && a.Status != EbookAttemptStatus.InProgress),
            TotalPoints = GradedPoints(fields),
            Pages = pages.Select(page => ToPageView(page, includeKey: true)).ToList()
        };
    }

    public async Task<int> SaveFieldAsync(
        ClaimsPrincipal user,
        int ebookId,
        EbookFieldSave input)
    {
        await using var context = await contextFactory.CreateDbContextAsync();

        var ebook = await FindForStaffAsync(context, user, ebookId, track: false)
            ?? throw new UnauthorizedAccessException();

        var page = await context.EbookPages
            .FirstOrDefaultAsync(item =>
                item.EbookId == ebookId && item.PageNumber == input.PageNumber)
            ?? throw new ValidationException("That page does not exist.");

        if (!Enum.IsDefined((EbookFieldKind)(int)input.Type))
        {
            throw new ValidationException("Unknown field type.");
        }

        if (input.Points is < 0 or > 1000)
        {
            throw new ValidationException("Points must be between 0 and 1000.");
        }

        var field = input.Id == 0
            ? new EbookField { EbookPageId = page.Id, Order = int.MaxValue }
            : await context.EbookFields.FirstOrDefaultAsync(item =>
                  item.Id == input.Id && item.Page.EbookId == ebookId)
              ?? throw new ValidationException("That field no longer exists.");

        // Keep it on the page and big enough to tap.
        var width = Math.Clamp(input.Width, 0.02, 1);
        var height = Math.Clamp(input.Height, 0.012, 1);

        field.Kind = (EbookFieldKind)(int)input.Type;
        field.Width = width;
        field.Height = height;
        field.X = Math.Clamp(input.X, 0, 1 - width);
        field.Y = Math.Clamp(input.Y, 0, 1 - height);
        field.Label = Clean(input.Label, 100);
        field.GroupKey = field.Kind == EbookFieldKind.Choice
            ? Clean(input.GroupKey, 50) ?? $"p{page.PageNumber}g1"
            : null;
        // Cutting the key would cut an include line in half.
        if (input.AnswerKey?.Trim().Length > 500)
        {
            throw new ValidationException(
                "The answer and its include words are too long. Keep them under 500 characters.");
        }

        field.AnswerKey = Clean(input.AnswerKey, 500);
        field.Points = input.Points;
        field.AllowUpload = field.Kind == EbookFieldKind.Written && input.AllowUpload;
        field.QuestionText = field.Kind == EbookFieldKind.Written ? Clean(input.QuestionText, 500) : null;

        if (input.Id == 0)
        {
            context.EbookFields.Add(field);
        }

        await context.SaveChangesAsync();

        return field.Id;
    }

    public async Task<bool> DeleteFieldAsync(ClaimsPrincipal user, int ebookId, int fieldId)
    {
        await using var context = await contextFactory.CreateDbContextAsync();

        if (await FindForStaffAsync(context, user, ebookId, track: false) is null)
        {
            throw new UnauthorizedAccessException();
        }

        var field = await context.EbookFields.FirstOrDefaultAsync(item =>
            item.Id == fieldId && item.Page.EbookId == ebookId);

        if (field is null)
        {
            return false;
        }

        var uploads = await context.EbookAnswers
            .Where(answer => answer.EbookFieldId == fieldId && answer.AttachmentKey != null)
            .Select(answer => answer.AttachmentKey!)
            .ToListAsync();

        await context.EbookAnswers
            .Where(answer => answer.EbookFieldId == fieldId)
            .ExecuteDeleteAsync();

        context.EbookFields.Remove(field);
        await context.SaveChangesAsync();

        foreach (var key in uploads)
        {
            files.TryDelete(key);
        }

        return true;
    }

    public async Task SetPublishedAsync(ClaimsPrincipal user, int ebookId, bool published)
    {
        await using var context = await contextFactory.CreateDbContextAsync();

        var ebook = await FindForStaffAsync(context, user, ebookId, track: true)
            ?? throw new UnauthorizedAccessException();

        if (published && ebook.Status != EbookStatus.Ready)
        {
            throw new ValidationException("The ebook is not ready yet.");
        }

        ebook.IsPublished = published;
        await context.SaveChangesAsync();
    }

    // Converts the PDF again, replacing the detected fields. Not allowed
    // once students have answered, because their answers belong to fields.
    public async Task ReprocessAsync(ClaimsPrincipal user, int ebookId)
    {
        await using var context = await contextFactory.CreateDbContextAsync();

        var ebook = await FindForStaffAsync(context, user, ebookId, track: true)
            ?? throw new UnauthorizedAccessException();

        if (await context.EbookAttempts.AnyAsync(a => a.EbookId == ebookId))
        {
            throw new ValidationException(
                "Students have already started this ebook, so it cannot be converted again.");
        }

        var old = await context.EbookPages
            .Where(page => page.EbookId == ebookId)
            .Select(page => page.ImageName)
            .ToListAsync();

        await context.EbookPages.Where(page => page.EbookId == ebookId).ExecuteDeleteAsync();

        foreach (var name in old)
        {
            files.TryDelete(DbFileStore.Key(DbFileStore.EbooksArea, ebook.WorkspaceId, name));
        }

        ebook.Status = EbookStatus.Processing;
        ebook.ErrorMessage = null;
        ebook.PageCount = 0;
        ebook.IsPublished = false;
        await context.SaveChangesAsync();
    }

    public async Task DeleteAsync(ClaimsPrincipal user, int ebookId)
    {
        await using var context = await contextFactory.CreateDbContextAsync();

        var ebook = await FindForStaffAsync(context, user, ebookId, track: false)
            ?? throw new UnauthorizedAccessException();

        await DeleteForMaterialAsync(context, files, ebook.WorkspaceId, ebook.MaterialId);
    }

    // Removes the ebook of a material (pictures, fields and answers). Used
    // before a material is deleted.
    public static async Task DeleteForMaterialAsync(
        ApplicationDbContext context,
        DbFileStore files,
        int workspaceId,
        int materialId)
    {
        var ebook = await context.Ebooks
            .FirstOrDefaultAsync(item => item.MaterialId == materialId);

        if (ebook is null)
        {
            return;
        }

        var images = await context.EbookPages
            .Where(page => page.EbookId == ebook.Id)
            .Select(page => page.ImageName)
            .ToListAsync();

        var uploads = await context.EbookAnswers
            .Where(answer => answer.Attempt.EbookId == ebook.Id && answer.AttachmentKey != null)
            .Select(answer => answer.AttachmentKey!)
            .ToListAsync();

        await context.EbookAnswers
            .Where(answer => answer.Attempt.EbookId == ebook.Id)
            .ExecuteDeleteAsync();

        foreach (var key in uploads)
        {
            files.TryDelete(key);
        }

        await context.EbookAttempts.Where(a => a.EbookId == ebook.Id).ExecuteDeleteAsync();
        await context.EbookFields.Where(f => f.Page.EbookId == ebook.Id).ExecuteDeleteAsync();
        await context.EbookPages.Where(p => p.EbookId == ebook.Id).ExecuteDeleteAsync();
        await context.Ebooks.Where(e => e.Id == ebook.Id).ExecuteDeleteAsync();

        foreach (var name in images)
        {
            files.TryDelete(DbFileStore.Key(DbFileStore.EbooksArea, workspaceId, name));
        }
    }

    public async Task<List<EbookAttemptRow>> GetAttemptsAsync(ClaimsPrincipal user, int ebookId)
    {
        await using var context = await contextFactory.CreateDbContextAsync();

        if (await FindForStaffAsync(context, user, ebookId, track: false) is null)
        {
            throw new UnauthorizedAccessException();
        }

        return await context.EbookAttempts
            .AsNoTracking()
            .Where(a => a.EbookId == ebookId && a.Status != EbookAttemptStatus.InProgress)
            .OrderBy(a => a.Student.FullName)
            .ThenBy(a => a.AttemptNumber)
            .Select(a => new EbookAttemptRow
            {
                AttemptId = a.Id,
                StudentId = a.StudentId,
                StudentName = a.Student.FullName,
                AttemptNumber = a.AttemptNumber,
                Status = a.Status.ToString(),
                Score = a.Score,
                MaxScore = a.MaxScore,
                SubmittedAtUtc = a.SubmittedAtUtc
            })
            .ToListAsync();
    }

    public async Task<EbookAttemptMarking?> GetMarkingAsync(ClaimsPrincipal user, int attemptId)
    {
        await using var context = await contextFactory.CreateDbContextAsync();

        var attempt = await context.EbookAttempts
            .AsNoTracking()
            .Include(a => a.Student)
            .Include(a => a.Answers)
            .FirstOrDefaultAsync(a => a.Id == attemptId);

        if (attempt is null ||
            await FindForStaffAsync(context, user, attempt.EbookId, track: false) is not { } ebook)
        {
            return null;
        }

        var fields = await context.EbookFields
            .AsNoTracking()
            .Include(f => f.Page)
            .Where(f => f.Page.EbookId == attempt.EbookId)
            .ToListAsync();

        var answers = attempt.Answers.ToDictionary(a => a.EbookFieldId);

        // Everything the student wrote or chose, plus every written field
        // so the teacher can see unanswered ones as zero.
        var rows = new List<EbookMarkAnswer>();

        foreach (var field in fields
                     .OrderBy(f => f.Page.PageNumber)
                     .ThenBy(f => Math.Round(f.Y, 2))
                     .ThenBy(f => f.X))
        {
            answers.TryGetValue(field.Id, out var answer);

            if (field.Kind == EbookFieldKind.Choice && string.IsNullOrWhiteSpace(answer?.Text))
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(field.AnswerKey) && !HasWork(answer))
            {
                continue;
            }

            rows.Add(new EbookMarkAnswer
            {
                FieldId = field.Id,
                PageNumber = field.Page.PageNumber,
                Type = (EbookFieldType)(int)field.Kind,
                Label = field.Label,
                Question = field.QuestionText,
                File = FileOf(answer),
                Answer = field.Kind == EbookFieldKind.Choice ? field.Label : answer?.Text,
                AnswerKey = field.AnswerKey,
                MaxPoints = field.Points,
                Points = answer?.PointsAwarded,
                Feedback = answer?.TeacherFeedback
            });
        }

        return new EbookAttemptMarking
        {
            AttemptId = attempt.Id,
            EbookId = attempt.EbookId,
            Title = ebook.Material.Title,
            StudentName = attempt.Student.FullName,
            AttemptNumber = attempt.AttemptNumber,
            Status = attempt.Status.ToString(),
            Score = attempt.Score,
            MaxScore = attempt.MaxScore,
            Answers = rows
        };
    }

    // Saves the points a teacher gave to written answers and finishes the
    // attempt once none is left to mark.
    public async Task SaveMarksAsync(
        ClaimsPrincipal user,
        int attemptId,
        List<EbookMarkSave> marks)
    {
        await using var context = await contextFactory.CreateDbContextAsync();

        var attempt = await context.EbookAttempts
            .Include(a => a.Answers)
            .FirstOrDefaultAsync(a => a.Id == attemptId)
            ?? throw new UnauthorizedAccessException();

        if (await FindForStaffAsync(context, user, attempt.EbookId, track: false) is null)
        {
            throw new UnauthorizedAccessException();
        }

        if (attempt.Status == EbookAttemptStatus.InProgress)
        {
            throw new ValidationException("The student has not submitted this attempt yet.");
        }

        var fields = (await FieldsForAttemptAsync(context, attempt))
            .ToDictionary(f => f.Id);

        foreach (var mark in marks)
        {
            if (!fields.TryGetValue(mark.FieldId, out var field))
            {
                continue;
            }

            var answer = attempt.Answers.FirstOrDefault(a => a.EbookFieldId == mark.FieldId);

            if (answer is null)
            {
                answer = new EbookAnswer { EbookFieldId = field.Id };
                attempt.Answers.Add(answer);
            }

            answer.PointsAwarded = Math.Clamp(mark.Points, 0, field.Points);
            answer.TeacherFeedback = Clean(mark.Feedback, 1000);
        }

        Recalculate(attempt, fields.Values.ToList());
        await SyncHomeworkAsync(context, attempt);

        await context.SaveChangesAsync();
    }

    // ---------------------------------------------------------------
    // Student
    // ---------------------------------------------------------------

    public async Task<EbookStudentView?> GetForStudentAsync(
        ClaimsPrincipal user,
        int ebookId,
        int? homeworkId = null)
    {
        await using var context = await contextFactory.CreateDbContextAsync();

        var access = await FindForStudentAsync(context, user, ebookId);

        if (access is null)
        {
            return null;
        }

        var (ebook, student, watermark) = access.Value;

        Assignment? homework = null;

        if (homeworkId is { } id)
        {
            homework = await FindHomeworkAsync(context, ebook, student.StudentId, user, id);

            if (homework is null)
            {
                return null;
            }
        }

        var attempt = await context.EbookAttempts
            .Include(a => a.Answers)
            .Where(a => a.EbookId == ebookId && a.StudentId == student.StudentId &&
                        a.AssignmentId == homeworkId)
            .OrderByDescending(a => a.AttemptNumber)
            .FirstOrDefaultAsync();

        if (attempt is null)
        {
            var number = (await context.EbookAttempts
                .Where(a => a.EbookId == ebookId && a.StudentId == student.StudentId)
                .MaxAsync(a => (int?)a.AttemptNumber) ?? 0) + 1;

            attempt = NewAttempt(ebook, student.StudentId, number);
            attempt.AssignmentId = homeworkId;
            context.EbookAttempts.Add(attempt);
            await context.SaveChangesAsync();
        }

        return await BuildStudentViewAsync(context, ebook, attempt, watermark, homework);
    }

    // The homework, when this student is meant to do it in this ebook.
    private static async Task<Assignment?> FindHomeworkAsync(
        ApplicationDbContext context,
        Ebook ebook,
        int studentId,
        ClaimsPrincipal user,
        int homeworkId)
    {
        var homework = await context.Assignments
            .AsNoTracking()
            .FirstOrDefaultAsync(a =>
                a.Id == homeworkId &&
                a.EbookId == ebook.Id &&
                a.WorkspaceId == ebook.WorkspaceId &&
                a.IsPublished &&
                !a.IsArchived);

        if (homework?.GroupId is not { } groupId)
        {
            return homework;
        }

        var userId = StudentAccess.GetUserId(user);

        var member = await context.GroupMembers.AnyAsync(m =>
            m.GroupId == groupId &&
            m.UserId == userId &&
            m.Role == GroupRole.Student &&
            m.Status == GroupMemberStatus.Active);

        return member ? homework : null;
    }

    // "1-3,5" to {1, 2, 3, 5}; null when there is no restriction.
    internal static HashSet<int>? ParsePages(string? text) => EbookPageList.Parse(text);

    // {1, 2, 3, 5} to "1-3,5".
    internal static string FormatPages(IEnumerable<int> pages) => EbookPageList.Format(pages);

    // The ebooks a teacher or assistant may give as homework, with the
    // points on each page.
    public async Task<List<EbookOption>> GetOptionsAsync(ClaimsPrincipal user)
    {
        await using var context = await contextFactory.CreateDbContextAsync();

        var scope = await StaffAccess.ResolveAsync(context, user);

        var ebooks = await context.Ebooks
            .AsNoTracking()
            .Where(e => e.WorkspaceId == scope.WorkspaceId && e.Status == EbookStatus.Ready)
            .Select(e => new
            {
                e.Id,
                e.Material.Title,
                e.IsPublished,
                GroupId = e.Material.Lesson.GroupId,
                GroupName = e.Material.Lesson.Group != null ? e.Material.Lesson.Group.Name : null,
                Pages = e.Pages.OrderBy(p => p.PageNumber).Select(p => new
                {
                    p.PageNumber,
                    Fields = p.Fields.Select(f => new { f.Kind, f.AnswerKey, f.AllowUpload, f.Points })
                })
            })
            .OrderBy(e => e.Title)
            .ToListAsync();

        return ebooks
            .Where(e => scope.Covers(e.GroupId))
            .Select(e => new EbookOption
            {
                EbookId = e.Id,
                Title = e.Title,
                GroupId = e.GroupId,
                GroupName = e.GroupName,
                IsPublished = e.IsPublished,
                Pages = e.Pages.Select(p => new EbookPageOption
                {
                    Number = p.PageNumber,
                    Points = p.Fields
                        .Select(f => new EbookField
                        {
                            Kind = f.Kind, AnswerKey = f.AnswerKey, AllowUpload = f.AllowUpload, Points = f.Points
                        })
                        .Where(IsGraded)
                        .Sum(f => f.Points)
                }).ToList()
            })
            .ToList();
    }

    // Checks the ebook and pages of a homework, and returns the points that
    // can be earned on them. Used by the assignment form.
    internal static async Task<(decimal Max, string Pages)> HomeworkSetupAsync(
        ApplicationDbContext context,
        int workspaceId,
        int ebookId,
        string? pagesText,
        int? groupId,
        bool publishing)
    {
        var chosen = ParsePages(pagesText);

        if (chosen is null || chosen.Count == 0)
        {
            throw new ValidationException("Select at least one page of the ebook.");
        }

        var ebook = await context.Ebooks
            .AsNoTracking()
            .Where(e => e.Id == ebookId && e.WorkspaceId == workspaceId && e.Status == EbookStatus.Ready)
            .Select(e => new
            {
                e.IsPublished,
                e.PageCount,
                LessonGroupId = e.Material.Lesson.GroupId,
                LessonGroup = e.Material.Lesson.Group != null ? e.Material.Lesson.Group.Name : null
            })
            .FirstOrDefaultAsync()
            ?? throw new ValidationException("That ebook was not found.");

        if (ebook.LessonGroupId is { } lessonGroup && lessonGroup != groupId)
        {
            throw new ValidationException(
                $"This ebook belongs to the group \"{ebook.LessonGroup}\". Choose that group for the homework.");
        }

        if (publishing && !ebook.IsPublished)
        {
            throw new ValidationException("Publish the ebook first, so students can open it.");
        }

        var pages = chosen.Where(p => p >= 1 && p <= ebook.PageCount).ToList();

        var fields = await context.EbookFields
            .Include(f => f.Page)
            .Where(f => f.Page.EbookId == ebookId && pages.Contains(f.Page.PageNumber))
            .ToListAsync();

        var max = GradedPoints(fields);

        if (max <= 0)
        {
            throw new ValidationException(
                "Those pages have no answer spaces with points. Choose pages with questions.");
        }

        return (max, FormatPages(pages));
    }

    // The fields that count for this attempt: all of them, or only those on
    // the pages of its homework.
    private static async Task<List<EbookField>> FieldsForAttemptAsync(
        ApplicationDbContext context,
        EbookAttempt attempt)
    {
        var fields = await context.EbookFields
            .Include(f => f.Page)
            .Where(f => f.Page.EbookId == attempt.EbookId)
            .ToListAsync();

        if (attempt.AssignmentId is not { } homeworkId)
        {
            return fields;
        }

        var pages = ParsePages(await context.Assignments
            .Where(a => a.Id == homeworkId)
            .Select(a => a.EbookPages)
            .FirstOrDefaultAsync());

        return pages is null ? fields : fields.Where(f => pages.Contains(f.Page.PageNumber)).ToList();
    }

    // A homework attempt is the student's submission: its mark goes to the
    // gradebook and is shown to the student once it is final.
    private static async Task SyncHomeworkAsync(ApplicationDbContext context, EbookAttempt attempt)
    {
        if (attempt.AssignmentId is not { } assignmentId || attempt.SubmittedAtUtc is not { } submittedAt)
        {
            return;
        }

        var submission = await context.HomeworkSubmissions.FirstOrDefaultAsync(s =>
            s.AssignmentId == assignmentId && s.StudentId == attempt.StudentId);

        if (submission is null)
        {
            submission = new HomeworkSubmission
            {
                WorkspaceId = attempt.WorkspaceId,
                AssignmentId = assignmentId,
                StudentId = attempt.StudentId,
                ResponseText = "Interactive ebook",
                SubmittedAtUtc = submittedAt
            };
            context.HomeworkSubmissions.Add(submission);
        }

        var now = DateTime.UtcNow;
        var done = attempt.Status == EbookAttemptStatus.Graded;

        submission.Score = done ? attempt.Score : null;
        submission.GradedAtUtc = done ? attempt.GradedAtUtc ?? now : null;
        submission.PublishedAtUtc = done ? submission.PublishedAtUtc ?? now : null;
        submission.UpdatedAtUtc = now;
    }

    // ---------------------------------------------------------------
    // Homework from ebook pages (teacher)
    // ---------------------------------------------------------------

    public async Task<int> CreateHomeworkAsync(
        ClaimsPrincipal user,
        int ebookId,
        EbookHomeworkRequest request)
    {
        await using var context = await contextFactory.CreateDbContextAsync();

        var ebook = await FindForStaffAsync(context, user, ebookId, track: false)
            ?? throw new UnauthorizedAccessException();

        if (ebook.Status != EbookStatus.Ready || !ebook.IsPublished)
        {
            throw new ValidationException("Publish the ebook first, so students can open it.");
        }

        var pages = request.Pages.Where(p => p >= 1 && p <= ebook.PageCount).Distinct().ToList();

        if (pages.Count == 0)
        {
            throw new ValidationException("Select at least one page.");
        }

        if (request.DueAtUtc <= DateTime.UtcNow)
        {
            throw new ValidationException("The due date must be in the future.");
        }

        var fields = await context.EbookFields
            .Include(f => f.Page)
            .Where(f => f.Page.EbookId == ebookId && pages.Contains(f.Page.PageNumber))
            .ToListAsync();

        var max = GradedPoints(fields);

        if (max <= 0)
        {
            throw new ValidationException(
                "Those pages have no answer spaces with points. Choose pages with questions.");
        }

        var lesson = await context.Lessons
            .AsNoTracking()
            .Where(l => l.Id == ebook.Material.LessonId)
            .Select(l => new { l.GroupId })
            .FirstAsync();

        var label = FormatPages(pages);
        var title = Clean(request.Title, 150) ?? $"{ebook.Material.Title} (pages {label})";

        var assignment = new Assignment
        {
            WorkspaceId = ebook.WorkspaceId,
            GroupId = lesson.GroupId,
            Title = title,
            Instructions = $"Complete pages {label} of the interactive ebook \"{ebook.Material.Title}\" and submit.",
            DueAtUtc = request.DueAtUtc,
            MaxScore = max,
            AllowLateSubmissions = false,
            IsPublished = true,
            EbookId = ebookId,
            EbookPages = label
        };

        context.Assignments.Add(assignment);
        await context.SaveChangesAsync();

        return assignment.Id;
    }

    // Starts another try. Only once the last one was submitted.
    public async Task<EbookStudentView?> NewAttemptAsync(ClaimsPrincipal user, int ebookId)
    {
        await using var context = await contextFactory.CreateDbContextAsync();

        var access = await FindForStudentAsync(context, user, ebookId);

        if (access is null)
        {
            return null;
        }

        var (ebook, student, watermark) = access.Value;

        var last = await context.EbookAttempts
            .Where(a => a.EbookId == ebookId && a.StudentId == student.StudentId && a.AssignmentId == null)
            .OrderByDescending(a => a.AttemptNumber)
            .FirstOrDefaultAsync();

        if (last is { Status: EbookAttemptStatus.InProgress })
        {
            return await GetForStudentAsync(user, ebookId);
        }

        var number = (await context.EbookAttempts
            .Where(a => a.EbookId == ebookId && a.StudentId == student.StudentId)
            .MaxAsync(a => (int?)a.AttemptNumber) ?? 0) + 1;

        var attempt = NewAttempt(ebook, student.StudentId, number);
        context.EbookAttempts.Add(attempt);
        await context.SaveChangesAsync();

        return await BuildStudentViewAsync(context, ebook, attempt, watermark);
    }

    // Answers are saved as the student types, so a closed tab loses nothing.
    public async Task SaveAnswersAsync(
        ClaimsPrincipal user,
        int attemptId,
        Dictionary<int, string> answers)
    {
        await using var context = await contextFactory.CreateDbContextAsync();

        var attempt = await OwnAttemptAsync(context, user, attemptId, track: true)
            ?? throw new UnauthorizedAccessException();

        if (attempt.Status != EbookAttemptStatus.InProgress)
        {
            throw new ValidationException("This attempt was already submitted.");
        }

        await ApplyAnswersAsync(context, attempt, answers);
        await context.SaveChangesAsync();
    }

    // A photo or PDF of the student's working for a written answer that
    // allows it. One file per answer: a new one replaces the old.
    public async Task<EbookAnswerFile> UploadAnswerFileAsync(
        ClaimsPrincipal user,
        int attemptId,
        int fieldId,
        string fileName,
        Stream content)
    {
        await using var context = await contextFactory.CreateDbContextAsync();

        var attempt = await OwnAttemptAsync(context, user, attemptId, track: true)
            ?? throw new UnauthorizedAccessException();

        if (attempt.Status != EbookAttemptStatus.InProgress)
        {
            throw new ValidationException("This attempt was already submitted.");
        }

        var field = await context.EbookFields.FirstOrDefaultAsync(f =>
                        f.Id == fieldId && f.Page.EbookId == attempt.EbookId)
                    ?? throw new UnauthorizedAccessException();

        if (field.Kind != EbookFieldKind.Written || !field.AllowUpload)
        {
            throw new ValidationException("This answer does not take a file.");
        }

        var extension = Path.GetExtension(fileName).ToLowerInvariant();

        if (extension is not (".jpg" or ".jpeg" or ".png" or ".pdf"))
        {
            throw new ValidationException("Upload a photo (JPG or PNG) or a PDF.");
        }

        using var buffer = new MemoryStream();
        var tooBig = new ValidationException("The file is too big. The limit is 10 MB.");
        var chunk = new byte[81920];
        int read;

        while ((read = await content.ReadAsync(chunk)) > 0)
        {
            if (buffer.Length + read > EbookUploadLimits.MaxBytes)
            {
                throw tooBig;
            }

            buffer.Write(chunk, 0, read);
        }

        // The type comes from the bytes, never from the name or the browser.
        var bytes = buffer.GetBuffer().AsSpan(0, (int)buffer.Length);
        var contentType = SniffUpload(bytes);

        if (contentType is null ||
            contentType == "application/pdf" != (extension == ".pdf"))
        {
            throw new ValidationException("That file is not a real photo (JPG, PNG) or PDF.");
        }

        var key = DbFileStore.Key(
            DbFileStore.EbooksArea,
            attempt.WorkspaceId,
            $"ans-{attempt.Id}-{field.Id}-{Guid.NewGuid():N}{extension}");

        buffer.Position = 0;
        await files.SaveAsync(key, buffer, EbookUploadLimits.MaxBytes, tooBig.Message);

        var answer = attempt.Answers.FirstOrDefault(a => a.EbookFieldId == fieldId);
        var oldKey = answer?.AttachmentKey;

        if (answer is null)
        {
            answer = new EbookAnswer { EbookFieldId = fieldId };
            attempt.Answers.Add(answer);
        }

        answer.AttachmentKey = key;
        answer.AttachmentName = Clean(Path.GetFileName(fileName), 200) ?? "file" + extension;
        answer.AttachmentContentType = contentType;

        try
        {
            await context.SaveChangesAsync();
        }
        catch
        {
            files.TryDelete(key);
            throw;
        }

        if (oldKey is not null)
        {
            files.TryDelete(oldKey);
        }

        return FileOf(answer)!;
    }

    public async Task RemoveAnswerFileAsync(ClaimsPrincipal user, int attemptId, int fieldId)
    {
        await using var context = await contextFactory.CreateDbContextAsync();

        var attempt = await OwnAttemptAsync(context, user, attemptId, track: true)
            ?? throw new UnauthorizedAccessException();

        if (attempt.Status != EbookAttemptStatus.InProgress)
        {
            throw new ValidationException("This attempt was already submitted.");
        }

        var answer = attempt.Answers.FirstOrDefault(a => a.EbookFieldId == fieldId);

        if (answer?.AttachmentKey is not { } key)
        {
            return;
        }

        answer.AttachmentKey = answer.AttachmentName = answer.AttachmentContentType = null;
        await context.SaveChangesAsync();

        files.TryDelete(key);
    }

    // The uploaded file of one answer, for the student who wrote it and the
    // staff of the ebook. Null when there is none or it is not theirs.
    public async Task<(Stream Content, string ContentType, string Name)?> OpenAnswerFileAsync(
        ClaimsPrincipal user,
        int attemptId,
        int fieldId)
    {
        await using var context = await contextFactory.CreateDbContextAsync();

        var attempt = await context.EbookAttempts
            .AsNoTracking()
            .Include(a => a.Student)
            .Include(a => a.Answers.Where(x => x.EbookFieldId == fieldId))
            .FirstOrDefaultAsync(a => a.Id == attemptId);

        var answer = attempt?.Answers.FirstOrDefault();

        if (attempt is null || answer?.AttachmentKey is null)
        {
            return null;
        }

        var isOwner = attempt.Student.UserId == user.FindFirstValue(ClaimTypes.NameIdentifier);

        if (!isOwner && await FindForStaffAsync(context, user, attempt.EbookId, track: false) is null)
        {
            throw new UnauthorizedAccessException();
        }

        var stream = files.Open(answer.AttachmentKey);

        return stream is null
            ? null
            : (stream, answer.AttachmentContentType ?? "application/octet-stream", answer.AttachmentName ?? "file");
    }

    // "image/jpeg", "image/png" or "application/pdf" by the first bytes.
    internal static string? SniffUpload(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            return "image/jpeg";
        }

        if (bytes.Length >= 8 && bytes[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
        {
            return "image/png";
        }

        // A PDF starts with %PDF- (some tools put a few bytes before it).
        var head = bytes[..Math.Min(bytes.Length, 1024)];

        return head.IndexOf("%PDF-"u8) >= 0 ? "application/pdf" : null;
    }

    public async Task<EbookStudentView?> SubmitAsync(
        ClaimsPrincipal user,
        int attemptId,
        Dictionary<int, string> answers)
    {
        await using var context = await contextFactory.CreateDbContextAsync();

        var attempt = await OwnAttemptAsync(context, user, attemptId, track: true)
            ?? throw new UnauthorizedAccessException();

        if (attempt.Status != EbookAttemptStatus.InProgress)
        {
            throw new ValidationException("This attempt was already submitted.");
        }

        var access = await FindForStudentAsync(context, user, attempt.EbookId);

        if (access is null)
        {
            throw new UnauthorizedAccessException();
        }

        Assignment? homework = null;

        if (attempt.AssignmentId is { } homeworkId)
        {
            homework = await FindHomeworkAsync(
                context, access.Value.Ebook, attempt.StudentId, user, homeworkId)
                ?? throw new UnauthorizedAccessException();

            if (DateTime.UtcNow > homework.DueAtUtc && !homework.AllowLateSubmissions)
            {
                throw new ValidationException("The deadline for this homework has passed.");
            }
        }

        await ApplyAnswersAsync(context, attempt, answers);

        var fields = await FieldsForAttemptAsync(context, attempt);

        var now = DateTime.UtcNow;
        attempt.SubmittedAtUtc = now;

        await MarkAnswersAsync(attempt, fields);

        Recalculate(attempt, fields);
        await SyncHomeworkAsync(context, attempt);

        await context.SaveChangesAsync();

        return await BuildStudentViewAsync(context, access.Value.Ebook, attempt, access.Value.Watermark, homework);
    }

    private const string AiMarkPrefix = "Marked by AI";

    // Choices are marked from the key; blanks and written answers are
    // compared with their model answer by words, and what the words cannot
    // accept is judged by the AI. Used on submit and when the teacher
    // rechecks an attempt, so it starts again from the answers.
    private async Task MarkAnswersAsync(EbookAttempt attempt, List<EbookField> fields)
    {
        var keyedQuestions = fields
            .Where(f => f.Kind == EbookFieldKind.Choice && f.AnswerKey == "1")
            .Select(f => (f.EbookPageId, f.GroupKey))
            .ToHashSet();

        var needsAi = new List<(EbookField Field, EbookAnswer Answer, decimal Words)>();

        foreach (var field in fields)
        {
            var answer = attempt.Answers.FirstOrDefault(a => a.EbookFieldId == field.Id);

            if (answer is null || string.IsNullOrWhiteSpace(answer.Text))
            {
                continue;
            }

            // The working is in the uploaded photo or PDF, which only the
            // teacher can read: the typed part alone would be marked wrong.
            if (field.Kind == EbookFieldKind.Written && answer.AttachmentKey is not null)
            {
                continue;
            }

            if (field.Kind == EbookFieldKind.Choice)
            {
                // A wrong option has no key itself; it is wrong because the
                // question has another, correct option.
                answer.PointsAwarded = field.AnswerKey == "1"
                    ? field.Points
                    : keyedQuestions.Contains((field.EbookPageId, field.GroupKey)) ? 0 : null;
            }
            else if (!string.IsNullOrWhiteSpace(field.AnswerKey))
            {
                // An earlier AI comment is replaced; the teacher's own stays.
                if (answer.TeacherFeedback?.StartsWith(AiMarkPrefix, StringComparison.Ordinal) == true)
                {
                    answer.TeacherFeedback = null;
                }

                var words = AutoScore(field, answer.Text);

                // A written answer nothing matched is left for the teacher
                // unless the AI can judge it below.
                answer.PointsAwarded = field.Kind == EbookFieldKind.Written && words == 0 ? null : words;

                if (words < field.Points && ModelAnswerOf(field).Length > 0)
                {
                    needsAi.Add((field, answer, words));
                }
            }
        }

        if (needsAi.Count == 0)
        {
            return;
        }

        var marks = await aiMarker.MarkAsync(needsAi
            .Select(item => new AiMarkRequest(item.Field.Id, ModelAnswerOf(item.Field), item.Answer.Text!))
            .ToList());

        foreach (var (field, answer, words) in needsAi)
        {
            if (!marks.TryGetValue(field.Id, out var mark))
            {
                continue;
            }

            // Never less than the words earned; shares are not rounded up.
            var byAi = Math.Round(field.Points * mark.Fraction, 2, MidpointRounding.ToZero);

            answer.PointsAwarded = Math.Max(words, byAi);
            answer.TeacherFeedback ??= Clean(
                string.IsNullOrWhiteSpace(mark.Reason) ? AiMarkPrefix + "." : AiMarkPrefix + ": " + mark.Reason,
                1000);
        }
    }

    // The teacher asks for the answers to be marked again, for one attempt or
    // for every submitted attempt of the ebook (after fixing a model answer
    // or its include words). Marks given by hand on those answers are
    // replaced. Returns how many attempts were rechecked.
    public async Task<int> RecheckAsync(ClaimsPrincipal user, int ebookId, int? attemptId)
    {
        await using var context = await contextFactory.CreateDbContextAsync();

        if (await FindForStaffAsync(context, user, ebookId, track: false) is null)
        {
            throw new UnauthorizedAccessException();
        }

        var attempts = await context.EbookAttempts
            .Include(a => a.Answers)
            .Where(a => a.EbookId == ebookId &&
                        a.Status != EbookAttemptStatus.InProgress &&
                        (attemptId == null || a.Id == attemptId))
            .ToListAsync();

        if (attemptId is not null && attempts.Count == 0)
        {
            throw new ValidationException("That attempt was not submitted yet, so there is nothing to recheck.");
        }

        foreach (var attempt in attempts)
        {
            var fields = await FieldsForAttemptAsync(context, attempt);

            await MarkAnswersAsync(attempt, fields);
            Recalculate(attempt, fields);
            await SyncHomeworkAsync(context, attempt);
            await context.SaveChangesAsync();
        }

        return attempts.Count;
    }

    // ---------------------------------------------------------------
    // Page pictures
    // ---------------------------------------------------------------

    // Null when the page does not exist or this user may not see it.
    public async Task<EbookImage?> OpenPageImageAsync(
        ClaimsPrincipal user,
        int ebookId,
        int pageNumber)
    {
        await using var context = await contextFactory.CreateDbContextAsync();

        var name = await context.EbookPages
            .AsNoTracking()
            .Where(page => page.EbookId == ebookId && page.PageNumber == pageNumber)
            .Select(page => page.ImageName)
            .FirstOrDefaultAsync();

        if (name is null)
        {
            return null;
        }

        int workspaceId;

        if (user.IsInRole(AppRoles.Student))
        {
            var access = await FindForStudentAsync(context, user, ebookId);

            if (access is null)
            {
                return null;
            }

            workspaceId = access.Value.Ebook.WorkspaceId;
        }
        else
        {
            var ebook = await FindForStaffAsync(context, user, ebookId, track: false);

            if (ebook is null)
            {
                return null;
            }

            workspaceId = ebook.WorkspaceId;
        }

        var stream = files.Open(DbFileStore.Key(DbFileStore.EbooksArea, workspaceId, name));

        return stream is null ? null : new EbookImage(stream, "image/jpeg");
    }

    // ---------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------

    private static async Task<Ebook?> FindForStaffAsync(
        ApplicationDbContext context,
        ClaimsPrincipal user,
        int ebookId,
        bool track)
    {
        IQueryable<Ebook> query = context.Ebooks.Include(item => item.Material);

        if (!track)
        {
            query = query.AsNoTracking();
        }

        var ebook = await query.FirstOrDefaultAsync(item => item.Id == ebookId);

        if (ebook is null)
        {
            return null;
        }

        try
        {
            var scope = await StaffAccess.ForLessonAsync(context, user, ebook.Material.LessonId);

            return scope.WorkspaceId == ebook.WorkspaceId ? ebook : null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static async Task<(Ebook Ebook, StudentAccessInfo Student, string Watermark)?> FindForStudentAsync(
        ApplicationDbContext context,
        ClaimsPrincipal user,
        int ebookId)
    {
        var ebook = await context.Ebooks
            .AsNoTracking()
            .Include(item => item.Material)
            .ThenInclude(item => item.Lesson)
            .FirstOrDefaultAsync(item =>
                item.Id == ebookId &&
                item.IsPublished &&
                item.Status == EbookStatus.Ready &&
                item.Material.IsPublished &&
                !item.Material.Lesson.IsArchived);

        if (ebook is null)
        {
            return null;
        }

        var access = await StudentAccess.ResolveAsync(
            context,
            user,
            ebook.WorkspaceId,
            ebook.Material.Lesson.GroupId);

        if (access is null)
        {
            return null;
        }

        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;

        if (!await GroupBilling.CanOpenLessonAsync(
                context, ebook.Material.Lesson, GroupRole.Student, userId))
        {
            return null;
        }

        var code = await context.Students
            .AsNoTracking()
            .Where(item => item.Id == access.StudentId)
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

        return (ebook, access, code?.Trim() ?? string.Empty);
    }

    private static async Task<EbookAttempt?> OwnAttemptAsync(
        ApplicationDbContext context,
        ClaimsPrincipal user,
        int attemptId,
        bool track)
    {
        var userId = StudentAccess.GetUserId(user);

        IQueryable<EbookAttempt> query = context.EbookAttempts.Include(a => a.Answers);

        return await query.FirstOrDefaultAsync(a =>
            a.Id == attemptId && a.Student.UserId == userId);
    }

    private static EbookAttempt NewAttempt(Ebook ebook, int studentId, int number) =>
        new()
        {
            EbookId = ebook.Id,
            WorkspaceId = ebook.WorkspaceId,
            StudentId = studentId,
            AttemptNumber = number
        };

    private static async Task ApplyAnswersAsync(
        ApplicationDbContext context,
        EbookAttempt attempt,
        Dictionary<int, string> answers)
    {
        if (answers.Count == 0)
        {
            return;
        }

        var valid = await context.EbookFields
            .Where(f => f.Page.EbookId == attempt.EbookId && answers.Keys.Contains(f.Id))
            .Select(f => new { f.Id, f.Kind, f.GroupKey, f.Page.PageNumber })
            .ToListAsync();

        var validById = valid.ToDictionary(f => f.Id);

        foreach (var (fieldId, raw) in answers)
        {
            if (!validById.TryGetValue(fieldId, out var field))
            {
                continue;
            }

            var text = raw?.Trim() ?? string.Empty;

            if (text.Length > MaxAnswerLength)
            {
                text = text[..MaxAnswerLength];
            }

            // One option per multiple choice question.
            if (field.Kind == EbookFieldKind.Choice && text.Length > 0)
            {
                var siblings = await context.EbookFields
                    .Where(f => f.Page.EbookId == attempt.EbookId &&
                                f.Page.PageNumber == field.PageNumber &&
                                f.GroupKey == field.GroupKey &&
                                f.Id != fieldId)
                    .Select(f => f.Id)
                    .ToListAsync();

                foreach (var other in attempt.Answers.Where(a => siblings.Contains(a.EbookFieldId)))
                {
                    other.Text = null;
                }
            }

            var answer = attempt.Answers.FirstOrDefault(a => a.EbookFieldId == fieldId);

            if (answer is null)
            {
                if (text.Length == 0)
                {
                    continue;
                }

                attempt.Answers.Add(new EbookAnswer { EbookFieldId = fieldId, Text = text });
            }
            else
            {
                answer.Text = text.Length == 0 ? null : text;
            }
        }
    }

    // The points a blank or written answer earns by comparing its words with
    // the key. The key is the accepted answers (a blank's "a|b", or a written
    // model answer) followed by "include:" lines, as in quizzes:
    // - a blank close to one accepted answer earns all its points;
    // - each include word, number or sentence found in the answer earns an
    //   equal share. Small spelling mistakes are accepted, a sentence only
    //   has to be close, and "quoted" words must be exact;
    // - a written answer without includes is compared with each line of the
    //   model answer, the same way.
    // Less than full points means the AI is asked to judge the meaning.
    internal static decimal AutoScore(EbookField field, string? text)
    {
        var (accepted, terms) = IncludeLines.Split(field.AnswerKey);

        if (string.IsNullOrWhiteSpace(text))
        {
            return 0;
        }

        if (field.Kind == EbookFieldKind.Blank &&
            accepted.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Any(term => text.Length <= term.Length * 3 + 10 &&
                             AnswerMatcher.Matches(text, term, null)))
        {
            return field.Points;
        }

        if (terms.Count == 0 && field.Kind == EbookFieldKind.Written)
        {
            terms = AnswerMatcher.TermsOf(AnswerMatcher.WithInclude(accepted, int.MaxValue));
        }

        if (terms.Count == 0)
        {
            return 0;
        }

        var found = terms.Count(term => AnswerMatcher.Matches(text, term, null));

        // Marks have at most 2 decimals; a share is never rounded up.
        return found == terms.Count
            ? field.Points
            : Math.Round(field.Points * found / terms.Count, 2, MidpointRounding.ToZero);
    }

    // What the AI compares an answer with: the accepted answers or model
    // answer, and the words it must include.
    private static string ModelAnswerOf(EbookField field)
    {
        var (accepted, terms) = IncludeLines.Split(field.AnswerKey);

        var parts = new List<string>();

        if (accepted.Length > 0)
        {
            parts.Add(field.Kind == EbookFieldKind.Blank
                ? string.Join(" / ", accepted.Split('|', StringSplitOptions.RemoveEmptyEntries |
                                                         StringSplitOptions.TrimEntries))
                : accepted);
        }

        if (terms.Count > 0)
        {
            parts.Add("It must mention: " + string.Join("; ", terms.Select(t => t.Trim('"'))));
        }

        return string.Join("\n", parts);
    }

    // Points that can be earned. A multiple choice question counts once,
    // through its correct option.
    private static decimal GradedPoints(IEnumerable<EbookField> fields) =>
        fields.Where(IsGraded).Sum(field => field.Points);

    // A written answer with an upload is always marked, by the teacher,
    // even without a model answer.
    private static bool IsGraded(EbookField field) =>
        (!string.IsNullOrWhiteSpace(field.AnswerKey) ||
         field.Kind == EbookFieldKind.Written && field.AllowUpload) &&
        (field.Kind != EbookFieldKind.Choice || field.AnswerKey == "1");

    private static bool HasWork(EbookAnswer? answer) =>
        !string.IsNullOrWhiteSpace(answer?.Text) || answer?.AttachmentKey is not null;

    // Adds up the attempt and decides whether it is finished.
    private static void Recalculate(EbookAttempt attempt, List<EbookField> fields)
    {
        var graded = fields.Where(IsGraded).ToList();
        var answers = attempt.Answers.ToDictionary(a => a.EbookFieldId);

        decimal score = 0;
        var waiting = false;

        foreach (var field in graded)
        {
            answers.TryGetValue(field.Id, out var answer);

            if (field.Kind == EbookFieldKind.Written)
            {
                if (answer?.PointsAwarded is { } given)
                {
                    score += given;
                }
                else if (HasWork(answer))
                {
                    waiting = true;
                }
            }
            else if (answer?.PointsAwarded is { } points)
            {
                score += points;
            }
        }

        attempt.MaxScore = graded.Sum(field => field.Points);
        attempt.Score = score;

        if (attempt.Status == EbookAttemptStatus.InProgress && attempt.SubmittedAtUtc is null)
        {
            return;
        }

        if (waiting)
        {
            attempt.Status = EbookAttemptStatus.AwaitingMarking;
            attempt.GradedAtUtc = null;
        }
        else
        {
            attempt.Status = EbookAttemptStatus.Graded;
            attempt.GradedAtUtc ??= DateTime.UtcNow;
        }
    }

    private static async Task<EbookStudentView> BuildStudentViewAsync(
        ApplicationDbContext context,
        Ebook ebook,
        EbookAttempt attempt,
        string watermark,
        Assignment? homework = null)
    {
        var pages = await context.EbookPages
            .AsNoTracking()
            .Include(page => page.Fields)
            .Where(page => page.EbookId == ebook.Id)
            .OrderBy(page => page.PageNumber)
            .ToListAsync();

        // Homework shows only the pages the teacher chose.
        if (ParsePages(homework?.EbookPages) is { } chosen)
        {
            pages = pages.Where(page => chosen.Contains(page.PageNumber)).ToList();
        }

        var fields = pages.SelectMany(page => page.Fields).ToList();
        var answers = attempt.Answers.ToDictionary(a => a.EbookFieldId);
        var submitted = attempt.Status != EbookAttemptStatus.InProgress;

        var view = new EbookStudentView
        {
            EbookId = ebook.Id,
            LessonId = ebook.Material.LessonId,
            Title = ebook.Material.Title,
            WatermarkText = watermark,
            HasAnswerKey = fields.Any(IsGraded),
            AttemptId = attempt.Id,
            AttemptNumber = attempt.AttemptNumber,
            Status = attempt.Status.ToString(),
            Score = attempt.Score,
            MaxScore = attempt.MaxScore,
            Pages = pages.Select(page => ToPageView(page, includeKey: false)).ToList(),
            HomeworkId = homework?.Id,
            HomeworkTitle = homework?.Title,
            HomeworkDueAtUtc = homework?.DueAtUtc,
            Answers = answers
                .Where(pair => !string.IsNullOrEmpty(pair.Value.Text))
                .ToDictionary(pair => pair.Key, pair => pair.Value.Text!),
            Files = answers
                .Where(pair => pair.Value.AttachmentKey is not null)
                .ToDictionary(pair => pair.Key, pair => FileOf(pair.Value)!)
        };

        if (submitted)
        {
            // Right or wrong for each answer that has a key, never the key.
            foreach (var field in fields)
            {
                if (!answers.TryGetValue(field.Id, out var answer) ||
                    !HasWork(answer) ||
                    (answer.PointsAwarded is null && !IsGraded(field)))
                {
                    continue;
                }

                view.Results[field.Id] = new EbookFieldResult
                {
                    FieldId = field.Id,
                    MaxPoints = field.Points,
                    Points = answer.PointsAwarded,
                    IsCorrect = answer.PointsAwarded is { } given ? given >= field.Points : null,
                    Feedback = answer.TeacherFeedback
                };
            }
        }

        return view;
    }

    private static EbookPageView ToPageView(EbookPage page, bool includeKey) =>
        new()
        {
            PageNumber = page.PageNumber,
            WidthPx = page.WidthPx,
            HeightPx = page.HeightPx,
            HasText = page.HasText,
            Fields = page.Fields
                .OrderBy(field => Math.Round(field.Y, 2))
                .ThenBy(field => field.X)
                .Select(field => new EbookFieldView
                {
                    Id = field.Id,
                    Type = (EbookFieldType)(int)field.Kind,
                    X = field.X,
                    Y = field.Y,
                    Width = field.Width,
                    Height = field.Height,
                    Label = field.Label,
                    GroupKey = field.GroupKey,
                    AnswerKey = includeKey ? field.AnswerKey : null,
                    Points = includeKey ? field.Points : 0,
                    AllowUpload = field.AllowUpload,
                    QuestionText = field.QuestionText
                })
                .ToList()
        };

    private static EbookAnswerFile? FileOf(EbookAnswer? answer) =>
        answer?.AttachmentKey is null
            ? null
            : new EbookAnswerFile
            {
                Name = answer.AttachmentName ?? "file",
                IsImage = answer.AttachmentContentType?.StartsWith("image/", StringComparison.Ordinal) == true
            };

    private static string? Clean(string? text, int maxLength)
    {
        var trimmed = text?.Trim();

        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return trimmed.Length > maxLength ? trimmed[..maxLength] : trimmed;
    }
}
