using System.Globalization;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// The notices nobody clicks a button for. Every few minutes this looks at
// the data - quizzes, homework, sessions, payments, members, reports - and
// tells the right people once. "Once" is a NotificationMarker per notice
// and person, so a restart or a second run never sends anything twice.
//
//   student   new / starting-soon quizzes, new / due-soon homework,
//             new, changed and cancelled sessions, payments
//   parent    payments, renewals due, new sessions (and what they cost)
//   teacher   closed quizzes, removed / banned students, low grades,
//             reports ready to publish, earnings of each billing cycle
//   assistant the same without any money, plus who has not paid 3 days
//             after a group's billing date
//
// Attendance (absent, late, low rate) and published reports are sent at the
// moment they happen, by AttendanceService and the Monthly report page.
public sealed class NotificationScheduleService(
    IServiceScopeFactory scopes,
    ILogger<NotificationScheduleService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan HeavyEvery = TimeSpan.FromMinutes(30);

    // How far back an event still counts as news.
    private const int RecentDays = 3;

    // A student below this average (with enough graded work) needs attention.
    public const decimal LowGradePercent = 50m;
    public const int LowGradeMinItems = 3;

    // Assistants hear about unpaid students this long after the billing date.
    public const int UnpaidAfterDays = 3;
    private const int UnpaidUntilDays = 10;

    private const int Cap = 500;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);

            var lastHeavy = DateTime.MinValue;
            using var timer = new PeriodicTimer(Interval);

            do
            {
                try
                {
                    var now = DateTime.UtcNow;
                    var heavy = now - lastHeavy >= HeavyEvery;
                    var sent = await RunOnceAsync(scopes, now, heavy, stoppingToken);

                    if (heavy)
                    {
                        lastHeavy = now;
                    }

                    if (sent > 0)
                    {
                        logger.LogInformation("Sent {Count} scheduled notice(s).", sent);
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.LogError(exception, "Scheduled notifications failed.");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
    }

    // Public so tests and tools can run it with their own clock. "Heavy" jobs
    // scan more data and only need to run every half hour.
    public static async Task<int> RunOnceAsync(
        IServiceScopeFactory scopes,
        DateTime nowUtc,
        bool heavy = true,
        CancellationToken cancellationToken = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<ApplicationDbContext>>();
        var notifications = scope.ServiceProvider.GetRequiredService<NotificationService>();
        var log = scope.ServiceProvider.GetRequiredService<ILogger<NotificationScheduleService>>();

        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        await using var marks = await factory.CreateDbContextAsync(cancellationToken);

        var run = new Run(db, new Sender(marks, notifications, log, nowUtc), nowUtc, cancellationToken);

        var jobs = new List<(string Name, Func<Task> Work)>
        {
            ("quizzes", run.QuizzesAsync),
            ("homework", run.HomeworkAsync),
            ("results", run.ResultsAsync),
            ("ebooks", run.EbooksAsync),
            ("sessions", run.SessionsAsync),
            ("materials", run.MaterialsAsync),
            ("payments", run.PaymentsAsync),
            ("dues", run.DuesAsync),
            ("removals", run.RemovalsAsync),
            ("organization-announcements", run.OrganizationAnnouncementsAsync)
        };

        if (heavy)
        {
            jobs.Add(("reports", run.ReportsReadyAsync));
            jobs.Add(("grades", run.LowGradesAsync));
            jobs.Add(("earnings", run.EarningsAsync));
            jobs.Add(("unpaid", run.UnpaidAsync));
        }

        foreach (var (name, work) in jobs)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                await work();
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // One failing job must not stop the others.
                log.LogError(exception, "Scheduled notifications ({Job}) failed.", name);
            }
        }

        return run.Sent.Sent;
    }

    // ------------------------------------------------------------ sending

    private sealed class Sender(
        ApplicationDbContext db,
        NotificationService notifications,
        ILogger log,
        DateTime nowUtc)
    {
        private readonly HashSet<string> _known = [];
        private readonly HashSet<string> _loaded = [];

        public int Sent { get; private set; }

        private async Task PreloadAsync(string prefix)
        {
            if (!_loaded.Add(prefix))
            {
                return;
            }

            var keys = await db.NotificationMarkers
                .AsNoTracking()
                .Where(marker => marker.Key.StartsWith(prefix))
                .Select(marker => marker.Key)
                .ToListAsync();

            _known.UnionWith(keys);
        }

        public async Task<bool> HasAsync(string prefix, string userId)
        {
            await PreloadAsync(prefix);
            return _known.Contains(prefix + userId);
        }

        // Records a notice as sent without sending it - for a reminder that a
        // notice sent just now already covers.
        public async Task SkipAsync(string prefix, string userId)
        {
            await PreloadAsync(prefix);

            if (!_known.Add(prefix + userId))
            {
                return;
            }

            db.NotificationMarkers.Add(new NotificationMarker { Key = prefix + userId, CreatedAtUtc = nowUtc });

            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                // Already recorded elsewhere.
                db.ChangeTracker.Clear();
            }
        }

        // Sends the notice unless this person already got it. False when it
        // was a repeat or could not be sent.
        public async Task<bool> OnceAsync(
            string prefix,
            string userId,
            int? workspaceId,
            NotificationType type,
            string title,
            string message,
            string? link)
        {
            await PreloadAsync(prefix);

            var key = prefix + userId;

            if (!_known.Add(key))
            {
                return false;
            }

            var marker = new NotificationMarker { Key = key, CreatedAtUtc = nowUtc };
            db.NotificationMarkers.Add(marker);

            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                // Someone else sent it between our check and now.
                db.Entry(marker).State = EntityState.Detached;
                return false;
            }

            try
            {
                await notifications.CreateAsync(
                    workspaceId,
                    userId,
                    type,
                    Cut(title, 150),
                    Cut(message, 1000),
                    link);

                Sent++;
                return true;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Forget the marker, so the next run tries again.
                db.NotificationMarkers.Remove(marker);
                await db.SaveChangesAsync();
                _known.Remove(key);

                log.LogWarning(exception, "Scheduled notice {Key} failed.", key);
                return false;
            }
        }
    }

    private static string Cut(string value, int max) =>
        value.Length <= max ? value : value[..(max - 1)] + "…";

    private static string Stamp(DateTime utc) =>
        utc.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture);

    private static string When(DateTime utc) =>
        WorkspaceTime.ToLocal(utc).ToString("ddd d MMM, HH:mm", CultureInfo.InvariantCulture);

    private static string Day(DateTime utc) =>
        WorkspaceTime.ToLocal(utc).ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    private static string Egp(decimal value) =>
        value.ToString("0.##", CultureInfo.InvariantCulture) + " EGP";

    // ------------------------------------------------------------ the jobs

    private sealed class Run(
        ApplicationDbContext db,
        Sender sender,
        DateTime now,
        CancellationToken ct)
    {
        private readonly Dictionary<int, List<string>> _students = [];
        private readonly Dictionary<int, (string? Owner, List<string> Assistants)> _staff = [];

        public Sender Sent => sender;

        private DateTime Recent => now.AddDays(-RecentDays);

        // --- who is who ---

        // The sign-ins of a group's active students, or of the whole
        // workspace when the work is not tied to a group.
        private async Task<List<string>> StudentsAsync(int workspaceId, int? groupId)
        {
            var cacheKey = groupId ?? -workspaceId;

            if (_students.TryGetValue(cacheKey, out var cached))
            {
                return cached;
            }

            var ids = groupId is { } group
                ? await db.GroupMembers
                    .AsNoTracking()
                    .Where(member =>
                        member.GroupId == group &&
                        member.Role == GroupRole.Student &&
                        member.Status == GroupMemberStatus.Active)
                    .Select(member => member.UserId)
                    .ToListAsync(ct)
                : await db.Students
                    .AsNoTracking()
                    .Where(student =>
                        student.WorkspaceId == workspaceId &&
                        !student.IsArchived &&
                        student.UserId != null)
                    .Select(student => student.UserId!)
                    .ToListAsync(ct);

            return _students[cacheKey] = ids.Distinct().ToList();
        }

        // The teacher of the group (or of the workspace) and its assistants.
        private async Task<(string? Owner, List<string> Assistants)> StaffAsync(
            int workspaceId,
            int? groupId)
        {
            var cacheKey = groupId ?? -workspaceId;

            if (_staff.TryGetValue(cacheKey, out var cached))
            {
                return cached;
            }

            string? owner;
            var assistants = new List<string>();

            if (groupId is { } group)
            {
                owner = await db.Groups
                    .AsNoTracking()
                    .Where(item => item.Id == group)
                    .Select(item => item.OwnerUserId)
                    .FirstOrDefaultAsync(ct);

                assistants = await db.GroupMembers
                    .AsNoTracking()
                    .Where(member =>
                        member.GroupId == group &&
                        member.Role == GroupRole.Assistant &&
                        member.Status == GroupMemberStatus.Active)
                    .Select(member => member.UserId)
                    .ToListAsync(ct);
            }
            else
            {
                owner = await db.Workspaces
                    .AsNoTracking()
                    .Where(item => item.Id == workspaceId)
                    .Select(item => item.OwnerUserId)
                    .FirstOrDefaultAsync(ct);
            }

            return _staff[cacheKey] = (owner, assistants.Distinct().ToList());
        }

        // Each confirmed parent, with the sign-in of the child they follow.
        private async Task<Dictionary<string, string>> ParentsAsync(IEnumerable<string> childIds)
        {
            var ids = childIds.Distinct().ToList();

            if (ids.Count == 0)
            {
                return [];
            }

            var rows = await db.Users
                .AsNoTracking()
                .Where(user =>
                    ids.Contains(user.Id) &&
                    user.ParentUserId != null &&
                    user.ParentLinkStatus == ParentLinks.Confirmed)
                .Select(user => new { Child = user.Id, Parent = user.ParentUserId! })
                .ToListAsync(ct);

            return rows.ToDictionary(row => row.Child, row => row.Parent);
        }

        private async Task<Dictionary<string, string>> NamesAsync(IEnumerable<string> userIds)
        {
            var ids = userIds.Distinct().ToList();

            if (ids.Count == 0)
            {
                return [];
            }

            var rows = await db.Users
                .AsNoTracking()
                .Where(user => ids.Contains(user.Id))
                .Select(user => new { user.Id, user.FullName })
                .ToListAsync(ct);

            return rows.ToDictionary(
                row => row.Id,
                row => string.IsNullOrWhiteSpace(row.FullName) ? "A student" : row.FullName.Trim());
        }

        // Parent id -> the names of their children among the given students.
        private static Dictionary<string, List<string>> ChildrenByParent(
            Dictionary<string, string> parents,
            Dictionary<string, string> names)
        {
            var result = new Dictionary<string, List<string>>();

            foreach (var (child, parent) in parents)
            {
                if (!result.TryGetValue(parent, out var list))
                {
                    result[parent] = list = [];
                }

                list.Add(names.GetValueOrDefault(child, "your child"));
            }

            return result;
        }

        private static string Join(List<string> names) =>
            names.Count <= 1
                ? names.FirstOrDefault() ?? "your child"
                : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];

        // --- quizzes: new, starting soon (students); closed (staff) ---

        public async Task QuizzesAsync()
        {
            var quizzes = await db.Quizzes
                .AsNoTracking()
                .Where(quiz =>
                    quiz.IsPublished &&
                    !quiz.IsArchived &&
                    quiz.AvailableUntilUtc > Recent)
                .OrderBy(quiz => quiz.Id)
                .Take(Cap)
                .Select(quiz => new
                {
                    quiz.Id,
                    quiz.WorkspaceId,
                    quiz.GroupId,
                    quiz.Title,
                    quiz.AvailableFromUtc,
                    quiz.AvailableUntilUtc
                })
                .ToListAsync(ct);

            foreach (var quiz in quizzes)
            {
                if (quiz.AvailableUntilUtc > now)
                {
                    var link = $"/student/quizzes/{quiz.Id}";
                    var opensLater = quiz.AvailableFromUtc > now;

                    foreach (var student in await StudentsAsync(quiz.WorkspaceId, quiz.GroupId))
                    {
                        var isNew = await sender.OnceAsync(
                            $"quiz-new:{quiz.Id}:", student, quiz.WorkspaceId,
                            NotificationType.Quiz,
                            $"New quiz: {quiz.Title}",
                            opensLater
                                ? $"Opens {When(quiz.AvailableFromUtc)} and closes {When(quiz.AvailableUntilUtc)}."
                                : $"Open now. It closes {When(quiz.AvailableUntilUtc)}.",
                            link);

                        // A quiz that is both new and about to start is one notice.
                        var startsSoon = opensLater && quiz.AvailableFromUtc <= now.AddHours(24);

                        if (isNew && startsSoon)
                        {
                            await sender.SkipAsync($"quiz-soon:{quiz.Id}:", student);
                        }
                        else if (startsSoon)
                        {
                            await sender.OnceAsync(
                                $"quiz-soon:{quiz.Id}:", student, quiz.WorkspaceId,
                                NotificationType.Quiz,
                                $"Quiz starting soon: {quiz.Title}",
                                $"It opens {When(quiz.AvailableFromUtc)} and closes {When(quiz.AvailableUntilUtc)}.",
                                link);
                        }
                    }

                    continue;
                }

                // Closed in the last few days: tell the staff how it went.
                var attempts = await db.QuizAttempts
                    .AsNoTracking()
                    .Where(attempt => attempt.QuizId == quiz.Id && attempt.SubmittedAtUtc != null)
                    .GroupBy(attempt => 1)
                    .Select(group => new
                    {
                        Submitted = group.Select(a => a.StudentId).Distinct().Count(),
                        Waiting = group.Count(a => a.Status == AttemptStatus.AwaitingMarking)
                    })
                    .FirstOrDefaultAsync(ct);

                var submitted = attempts?.Submitted ?? 0;
                var waiting = attempts?.Waiting ?? 0;

                var message = $"The deadline has passed. {submitted} student(s) submitted" +
                    (waiting > 0 ? $", {waiting} attempt(s) waiting to be marked." : ".");

                var (owner, assistants) = await StaffAsync(quiz.WorkspaceId, quiz.GroupId);

                foreach (var staff in Staff(owner, assistants))
                {
                    await sender.OnceAsync(
                        $"quiz-closed:{quiz.Id}:", staff, quiz.WorkspaceId,
                        NotificationType.Quiz,
                        $"Quiz closed: {quiz.Title}",
                        message,
                        $"/quizzes/{quiz.Id}/attempts");
                }
            }
        }

        private static IEnumerable<string> Staff(string? owner, List<string> assistants) =>
            (string.IsNullOrWhiteSpace(owner) ? assistants : assistants.Prepend(owner)).Distinct();

        // --- homework: new, due soon without a submission ---

        public async Task HomeworkAsync()
        {
            var items = await db.Assignments
                .AsNoTracking()
                .Where(item =>
                    item.IsPublished &&
                    !item.IsArchived &&
                    item.DueAtUtc > now)
                .OrderBy(item => item.Id)
                .Take(Cap)
                .Select(item => new { item.Id, item.WorkspaceId, item.GroupId, item.Title, item.DueAtUtc })
                .ToListAsync(ct);

            foreach (var item in items)
            {
                var link = $"/student/homework/{item.Id}";
                var dueSoon = item.DueAtUtc <= now.AddHours(24);

                List<string>? handedIn = null;

                foreach (var student in await StudentsAsync(item.WorkspaceId, item.GroupId))
                {
                    var isNew = await sender.OnceAsync(
                        $"hw-new:{item.Id}:", student, item.WorkspaceId,
                        NotificationType.Homework,
                        $"New homework: {item.Title}",
                        $"Due {When(item.DueAtUtc)}.",
                        link);

                    if (!dueSoon)
                    {
                        continue;
                    }

                    // New and already due within a day: one notice is enough.
                    if (isNew)
                    {
                        await sender.SkipAsync($"hw-soon:{item.Id}:", student);
                        continue;
                    }

                    handedIn ??= await db.HomeworkSubmissions
                        .AsNoTracking()
                        .Where(submission => submission.AssignmentId == item.Id &&
                                             submission.Student.UserId != null)
                        .Select(submission => submission.Student.UserId!)
                        .ToListAsync(ct);

                    if (handedIn.Contains(student))
                    {
                        continue;
                    }

                    await sender.OnceAsync(
                        $"hw-soon:{item.Id}:", student, item.WorkspaceId,
                        NotificationType.Homework,
                        $"Homework due soon: {item.Title}",
                        $"It is due {When(item.DueAtUtc)} and you have not handed it in yet.",
                        link);
                }
            }
        }

        // --- marks: homework and quiz results the student can now see ---

        // An organization's announcements from the last few days, told once
        // to each person they are for. The workspace is left empty, so they
        // stay out of a teacher's own notification history.
        public async Task OrganizationAnnouncementsAsync()
        {
            var since = now.AddDays(-3);
            var recent = await db.OrganizationAnnouncements
                .AsNoTracking()
                .Where(item => item.ArchivedAtUtc == null && item.PublishedAtUtc >= since &&
                               item.PublishedAtUtc <= now && item.Organization.IsActive)
                .OrderBy(item => item.PublishedAtUtc)
                .Include(item => item.Organization)
                .ToListAsync(ct);

            var left = Cap;

            foreach (var announcement in recent)
            {
                var prefix = $"orgnews:{announcement.Id}:";

                foreach (var userId in await OrganizationAnnouncementService.RecipientsAsync(db, announcement))
                {
                    if (await Sent.HasAsync(prefix, userId)) continue;
                    if (left-- <= 0) return;

                    await Sent.OnceAsync(prefix, userId, null, NotificationType.Announcement,
                        $"{announcement.Organization.Name}: {announcement.Title}", announcement.Body,
                        $"/organization-notices/{announcement.Id}");
                }
            }
        }

        public async Task ResultsAsync()
        {
            var homework = await db.HomeworkSubmissions
                .AsNoTracking()
                .Where(submission =>
                    submission.PublishedAtUtc != null &&
                    submission.PublishedAtUtc > Recent &&
                    submission.Score != null &&
                    submission.Student.UserId != null &&
                    // Ebook homework has its own notice, sent when it is marked.
                    submission.Assignment.EbookId == null)
                .OrderBy(submission => submission.Id)
                .Take(Cap)
                .Select(submission => new
                {
                    submission.Id,
                    submission.AssignmentId,
                    submission.WorkspaceId,
                    submission.Score,
                    submission.Assignment.MaxScore,
                    submission.Assignment.Title,
                    HasComment = submission.TeacherFeedback != null && submission.TeacherFeedback != "",
                    UserId = submission.Student.UserId!
                })
                .ToListAsync(ct);

            foreach (var item in homework)
            {
                await sender.OnceAsync(
                    $"hw-marked:{item.Id}:", item.UserId, item.WorkspaceId,
                    NotificationType.Homework,
                    $"Homework marked: {item.Title}",
                    $"You scored {item.Score:0.##} / {item.MaxScore:0.##}." +
                    (item.HasComment ? " Your teacher left a comment you can read." : ""),
                    $"/student/homework/{item.AssignmentId}");
            }

            var quizzes = await db.QuizAttempts
                .AsNoTracking()
                .Where(attempt =>
                    attempt.PublishedAtUtc != null &&
                    attempt.PublishedAtUtc > Recent &&
                    attempt.Score != null &&
                    attempt.Student.UserId != null)
                .OrderBy(attempt => attempt.Id)
                .Take(Cap)
                .Select(attempt => new
                {
                    attempt.Id,
                    attempt.QuizId,
                    attempt.WorkspaceId,
                    attempt.Score,
                    attempt.MaxScore,
                    attempt.Quiz.Title,
                    UserId = attempt.Student.UserId!
                })
                .ToListAsync(ct);

            foreach (var item in quizzes)
            {
                await sender.OnceAsync(
                    $"quiz-result:{item.Id}:", item.UserId, item.WorkspaceId,
                    NotificationType.Quiz,
                    $"Quiz result: {item.Title}",
                    $"You scored {item.Score:0.##} / {item.MaxScore:0.##}.",
                    $"/student/quizzes/{item.QuizId}");
            }
        }

        // --- interactive ebooks: the student's marks and comments are ready ---

        public async Task EbooksAsync()
        {
            var attempts = await db.EbookAttempts
                .AsNoTracking()
                .Where(attempt =>
                    attempt.Status == EbookAttemptStatus.Graded &&
                    attempt.GradedAtUtc > Recent &&
                    attempt.MaxScore > 0 &&
                    attempt.Student.UserId != null)
                .OrderBy(attempt => attempt.Id)
                .Take(Cap)
                .Select(attempt => new
                {
                    attempt.Id,
                    attempt.EbookId,
                    attempt.AssignmentId,
                    attempt.WorkspaceId,
                    attempt.Score,
                    attempt.MaxScore,
                    UserId = attempt.Student.UserId!,
                    Title = attempt.Ebook.Material.Title,
                    Comments = attempt.Answers.Count(answer =>
                        answer.TeacherFeedback != null &&
                        answer.TeacherFeedback != "" &&
                        !answer.TeacherFeedback.StartsWith("Marked by AI"))
                })
                .ToListAsync(ct);

            foreach (var attempt in attempts)
            {
                var link = attempt.AssignmentId is { } homework
                    ? $"/student/ebooks/{attempt.EbookId}?homework={homework}"
                    : $"/student/ebooks/{attempt.EbookId}";

                await sender.OnceAsync(
                    $"ebook-marked:{attempt.Id}:", attempt.UserId, attempt.WorkspaceId,
                    NotificationType.Homework,
                    $"Your exercise was marked: {attempt.Title}",
                    $"You scored {attempt.Score:0.##} / {attempt.MaxScore:0.##}." +
                    (attempt.Comments > 0 ? " Your teacher left comments you can read." : ""),
                    link);
            }
        }

        // --- sessions: new, changed, cancelled (students and parents) ---

        public async Task SessionsAsync()
        {
            var sessions = await db.ClassSessions
                .AsNoTracking()
                .Where(session =>
                    session.GroupId != null &&
                    // A lesson's QR attendance is not a class to announce.
                    session.AttendanceForLessonId == null &&
                    session.EndsAtUtc > now &&
                    (session.CreatedAtUtc > Recent || session.UpdatedAtUtc > Recent))
                .OrderBy(session => session.Id)
                .Take(Cap)
                .Select(session => new
                {
                    session.Id,
                    session.WorkspaceId,
                    GroupId = session.GroupId!.Value,
                    GroupName = session.Group!.Name,
                    session.Group.BillingInterval,
                    session.Group.JoinFeeEgp,
                    session.Title,
                    session.StartsAtUtc,
                    session.Status,
                    session.CancellationReason,
                    session.UpdatedAtUtc
                })
                .ToListAsync(ct);

            foreach (var session in sessions)
            {
                var cancelled = session.Status == SessionStatus.Cancelled;
                var changed = session.UpdatedAtUtc is not null;
                var perLesson = session.BillingInterval == BillingInterval.PerLesson;

                var prefix = cancelled
                    ? $"session-x:{session.Id}:"
                    : $"session:{session.Id}:{Stamp(session.StartsAtUtc)}:";

                var verb = cancelled ? "Session cancelled" : changed ? "Session updated" : "New session";
                var detail = cancelled
                    ? $"\"{session.Title}\" on {When(session.StartsAtUtc)} was cancelled" +
                      (string.IsNullOrWhiteSpace(session.CancellationReason) ? "." : $": {session.CancellationReason}")
                    : $"\"{session.Title}\" is on {When(session.StartsAtUtc)}.";

                var students = await StudentsAsync(session.WorkspaceId, session.GroupId);
                var link = $"/groups/{session.GroupId}/classroom";

                foreach (var student in students)
                {
                    await sender.OnceAsync(
                        prefix, student, session.WorkspaceId, NotificationType.Session,
                        $"{verb}: {session.GroupName}", detail, link);
                }

                var parents = await ParentsAsync(students);

                if (parents.Count == 0)
                {
                    continue;
                }

                var children = ChildrenByParent(parents, await NamesAsync(parents.Keys));
                var needsPayment = perLesson && !cancelled;

                foreach (var (parent, names) in children)
                {
                    var who = Join(names);

                    await sender.OnceAsync(
                        prefix, parent, session.WorkspaceId,
                        needsPayment ? NotificationType.Payment : NotificationType.Session,
                        needsPayment
                            ? $"{verb}, payment required: {session.GroupName}"
                            : $"{verb}: {session.GroupName}",
                        $"{who}: {detail}" +
                        (needsPayment
                            ? $" Lessons in this group are paid one by one (usually {Egp(session.JoinFeeEgp)} each)."
                            : string.Empty),
                        "/parent/payments");
                }
            }
        }

        // --- lesson files: newly published videos, PDFs and other files ---

        public async Task MaterialsAsync()
        {
            var materials = await db.LessonMaterials
                .AsNoTracking()
                .Where(material =>
                    material.IsPublished &&
                    material.PublishedAtUtc > Recent &&
                    !material.Lesson.IsArchived)
                .OrderBy(material => material.Id)
                .Take(Cap)
                .Select(material => new
                {
                    material.Id,
                    material.LessonId,
                    material.Title,
                    material.ContentType,
                    material.Lesson.WorkspaceId,
                    material.Lesson.GroupId,
                    LessonTitle = material.Lesson.Title,
                    GroupName = material.Lesson.Group != null ? material.Lesson.Group.Name : null
                })
                .ToListAsync(ct);

            // Several files put up on one lesson at once are one notice.
            foreach (var lesson in materials.GroupBy(material => material.LessonId))
            {
                var first = lesson.First();
                var link = $"/student/lessons/{first.LessonId}";

                foreach (var student in await StudentsAsync(first.WorkspaceId, first.GroupId))
                {
                    var fresh = new List<(int Id, string Title, string ContentType)>();

                    foreach (var material in lesson)
                    {
                        if (!await sender.HasAsync($"material:{material.Id}:", student))
                        {
                            fresh.Add((material.Id, material.Title, material.ContentType));
                        }
                    }

                    if (fresh.Count == 0)
                    {
                        continue;
                    }

                    var where = first.GroupName is null
                        ? $"In the lesson \"{first.LessonTitle}\"."
                        : $"{first.GroupName}, in the lesson \"{first.LessonTitle}\".";

                    var title = fresh.Count == 1
                        ? (fresh[0].ContentType.StartsWith("video/", StringComparison.OrdinalIgnoreCase)
                            ? $"New video: {fresh[0].Title}"
                            : $"New file: {fresh[0].Title}")
                        : $"{fresh.Count} new files: {first.LessonTitle}";

                    var sent = await sender.OnceAsync(
                        $"material:{fresh[0].Id}:", student, first.WorkspaceId,
                        NotificationType.Announcement,
                        title,
                        fresh.Count == 1
                            ? where
                            : where + " " + string.Join(", ", fresh.Select(item => item.Title)) + ".",
                        link);

                    if (!sent)
                    {
                        continue;
                    }

                    foreach (var item in fresh.Skip(1))
                    {
                        await sender.SkipAsync($"material:{item.Id}:", student);
                    }
                }
            }
        }

        // --- payments: received and failed (student and parent) ---

        public async Task PaymentsAsync()
        {
            var payments = await db.GroupPayments
                .AsNoTracking()
                .Where(payment =>
                    (payment.Status == GroupPaymentStatus.Paid && payment.PaidAtUtc > Recent) ||
                    (payment.Status == GroupPaymentStatus.Failed && payment.CreatedAtUtc > Recent))
                .OrderBy(payment => payment.Id)
                .Take(Cap)
                .Select(payment => new
                {
                    payment.Id,
                    payment.GroupId,
                    GroupName = payment.Group.Name,
                    payment.Group.WorkspaceId,
                    payment.StudentUserId,
                    payment.PaidByUserId,
                    payment.Status,
                    payment.Kind,
                    payment.AmountEgp,
                    payment.PeriodEndUtc,
                    LessonTitle = payment.Lesson != null ? payment.Lesson.Title : null
                })
                .ToListAsync(ct);

            if (payments.Count == 0)
            {
                return;
            }

            var parents = await ParentsAsync(payments.Select(payment => payment.StudentUserId));
            var names = await NamesAsync(payments.Select(payment => payment.StudentUserId));

            foreach (var payment in payments)
            {
                var paid = payment.Status == GroupPaymentStatus.Paid;
                var what = payment.Kind == GroupPaymentKind.Lesson && payment.LessonTitle is not null
                    ? $"the lesson \"{payment.LessonTitle}\""
                    : payment.Kind == GroupPaymentKind.Join
                        ? $"joining {payment.GroupName}"
                        : $"your {payment.GroupName} subscription";

                var covers = paid &&
                    payment.PeriodEndUtc is { } end &&
                    !BillingCycle.IsForever(end)
                    ? $" It covers you until {Day(end)}."
                    : string.Empty;

                var amount = Egp(payment.AmountEgp);
                var prefix = $"pay:{payment.Id}:";
                var link = $"/groups/{payment.GroupId}/classroom";
                var child = names.GetValueOrDefault(payment.StudentUserId, "Your child");
                var paidByParent = payment.PaidByUserId is not null &&
                                   payment.PaidByUserId != payment.StudentUserId;

                await sender.OnceAsync(
                    prefix, payment.StudentUserId, payment.WorkspaceId, NotificationType.Payment,
                    paid ? "Payment received" : "Payment failed",
                    paid
                        ? $"{amount} for {what} was received" +
                          (paidByParent ? " from your parent." : ".") + covers
                        : $"Your payment of {amount} for {what} did not go through. Please try again.",
                    link);

                if (parents.TryGetValue(payment.StudentUserId, out var parent))
                {
                    var own = payment.PaidByUserId == parent;

                    await sender.OnceAsync(
                        prefix, parent, payment.WorkspaceId, NotificationType.Payment,
                        paid ? "Payment received" : "Payment failed",
                        paid
                            ? (own
                                ? $"Your payment of {amount} for {child} ({what}) was received."
                                : $"{child}'s payment of {amount} for {what} was received.") +
                              covers.Replace("covers you until", "covers access until")
                            : $"The payment of {amount} for {child} ({what}) did not go through.",
                        "/parent/payments");
                }
            }
        }

        // --- renewals due: the parent gets what the student already gets ---

        public async Task DuesAsync()
        {
            var soon = now.AddDays(BillingCycle.ReminderDays);
            var soonWeekly = now.AddDays(BillingCycle.ReminderDaysFor(BillingInterval.Weekly));
            var lapsedSince = now.AddDays(-30);

            var due = await db.GroupMembers
                .AsNoTracking()
                .Where(member =>
                    member.Role == GroupRole.Student &&
                    member.Status == GroupMemberStatus.Active &&
                    member.PaidUntilUtc != null &&
                    !member.Group.IsArchived &&
                    member.Group.SuspendedAtUtc == null &&
                    ((member.PaidUntilUtc <= now && member.PaidUntilUtc > lapsedSince) ||
                     (member.PaidUntilUtc > now &&
                      member.PaidUntilUtc <= (member.Group.BillingInterval == BillingInterval.Weekly
                          ? soonWeekly
                          : soon))))
                .OrderBy(member => member.PaidUntilUtc)
                .Take(Cap)
                .Select(member => new
                {
                    member.Id,
                    member.UserId,
                    PaidUntil = member.PaidUntilUtc!.Value,
                    member.Group.WorkspaceId,
                    GroupName = member.Group.Name,
                    member.Group.JoinFeeEgp
                })
                .ToListAsync(ct);

            if (due.Count == 0)
            {
                return;
            }

            var parents = await ParentsAsync(due.Select(row => row.UserId));
            var names = await NamesAsync(due.Select(row => row.UserId));

            foreach (var row in due)
            {
                if (!parents.TryGetValue(row.UserId, out var parent))
                {
                    continue;
                }

                var paidUntil = DateTime.SpecifyKind(row.PaidUntil, DateTimeKind.Utc);
                var lapsed = paidUntil <= now;
                var child = names.GetValueOrDefault(row.UserId, "Your child");

                await sender.OnceAsync(
                    $"due-{(lapsed ? "lapsed" : "soon")}:{row.Id}:{Stamp(paidUntil)}:",
                    parent, row.WorkspaceId, NotificationType.Payment,
                    lapsed
                        ? $"{child}: {row.GroupName} locked, payment due"
                        : $"{child}: {row.GroupName} renews soon",
                    lapsed
                        ? $"{child}'s subscription to {row.GroupName} ended on {Day(paidUntil)}, so the group is locked. " +
                          $"Pay {Egp(row.JoinFeeEgp)} to unlock it."
                        : $"{child}'s subscription to {row.GroupName} ends on {Day(paidUntil)}. " +
                          $"Renew for {Egp(row.JoinFeeEgp)} to keep access.",
                    "/parent/payments");
            }
        }

        // --- removed or banned students (staff) ---

        public async Task RemovalsAsync()
        {
            var left = await db.GroupMembers
                .AsNoTracking()
                .Where(member =>
                    member.Role == GroupRole.Student &&
                    (member.Status == GroupMemberStatus.Banned || member.Status == GroupMemberStatus.Removed) &&
                    member.LeftAtUtc > Recent &&
                    !member.Group.IsArchived)
                .OrderBy(member => member.Id)
                .Take(Cap)
                .Select(member => new
                {
                    member.Id,
                    member.UserId,
                    member.GroupId,
                    member.Status,
                    LeftAtUtc = member.LeftAtUtc!.Value,
                    member.Group.WorkspaceId,
                    GroupName = member.Group.Name
                })
                .ToListAsync(ct);

            if (left.Count == 0)
            {
                return;
            }

            var names = await NamesAsync(left.Select(row => row.UserId));

            foreach (var row in left)
            {
                var banned = row.Status == GroupMemberStatus.Banned;
                var name = names.GetValueOrDefault(row.UserId, "A student");
                var (owner, assistants) = await StaffAsync(row.WorkspaceId, row.GroupId);

                foreach (var staff in Staff(owner, assistants))
                {
                    await sender.OnceAsync(
                        $"left:{row.Id}:{Stamp(row.LeftAtUtc)}:", staff, row.WorkspaceId,
                        NotificationType.StudentAlert,
                        $"{name} was {(banned ? "banned from" : "removed from")} {row.GroupName}",
                        $"{name} was {(banned ? "banned from" : "removed from")} {row.GroupName} on {Day(row.LeftAtUtc)}.",
                        $"/groups/{row.GroupId}/members");
                }
            }
        }

        // --- reports ready to publish (teacher, assistants) ---

        public async Task ReportsReadyAsync()
        {
            var workspaces = await db.Workspaces
                .AsNoTracking()
                .Where(workspace => workspace.IsActive)
                .OrderBy(workspace => workspace.Id)
                .Take(Cap)
                .Select(workspace => new { workspace.Id, workspace.OwnerUserId, workspace.TimeZoneId })
                .ToListAsync(ct);

            foreach (var workspace in workspaces)
            {
                var local = WorkspaceTime.ToLocal(now, workspace.TimeZoneId);
                var month = new DateOnly(local.Year, local.Month, 1).AddMonths(-1);
                var prefix = $"reports-ready:{workspace.Id}:{month:yyyyMM}:";

                if (await sender.HasAsync(prefix, workspace.OwnerUserId))
                {
                    continue;
                }

                // Students with a confirmed parent and no report for the month.
                var pending = await db.Students
                    .AsNoTracking()
                    .Where(student =>
                        student.WorkspaceId == workspace.Id &&
                        !student.IsArchived &&
                        student.UserId != null &&
                        db.Users.Any(user =>
                            user.Id == student.UserId &&
                            user.ParentUserId != null &&
                            user.ParentLinkStatus == ParentLinks.Confirmed) &&
                        !db.MonthlyPublications.Any(report =>
                            report.WorkspaceId == workspace.Id &&
                            report.StudentId == student.Id &&
                            report.Month == month))
                    .CountAsync(ct);

                if (pending == 0)
                {
                    continue;
                }

                var title = $"{month.ToString("MMMM yyyy", CultureInfo.InvariantCulture)} reports are ready to publish";
                var students = pending == 1 ? "1 student's report is" : $"{pending} students' reports are";

                await sender.OnceAsync(
                    prefix, workspace.OwnerUserId, workspace.Id, NotificationType.Report, title,
                    $"{students} ready for the parents. Review and publish them.",
                    "/reports/monthly");

                var assistants = await db.GroupMembers
                    .AsNoTracking()
                    .Where(member =>
                        member.Group.WorkspaceId == workspace.Id &&
                        !member.Group.IsArchived &&
                        member.Role == GroupRole.Assistant &&
                        member.Status == GroupMemberStatus.Active)
                    .Select(member => member.UserId)
                    .Distinct()
                    .ToListAsync(ct);

                foreach (var assistant in assistants)
                {
                    await sender.OnceAsync(
                        prefix, assistant, workspace.Id, NotificationType.Report, title,
                        $"{students} ready for the parents. The teacher publishes them.",
                        null);
                }
            }
        }

        // --- low grades (teacher, assistants) ---

        public async Task LowGradesAsync()
        {
            var since = now.AddDays(-60);

            var homework = await db.HomeworkSubmissions
                .AsNoTracking()
                .Where(submission =>
                    submission.Score != null &&
                    submission.SubmittedAtUtc > since &&
                    submission.Assignment.GroupId != null &&
                    submission.Assignment.MaxScore > 0 &&
                    submission.Student.UserId != null)
                .Take(5000)
                .Select(submission => new
                {
                    GroupId = submission.Assignment.GroupId!.Value,
                    UserId = submission.Student.UserId!,
                    Percent = submission.Score!.Value * 100m / submission.Assignment.MaxScore
                })
                .ToListAsync(ct);

            var quizzes = await db.QuizAttempts
                .AsNoTracking()
                .Where(attempt =>
                    attempt.Score != null &&
                    attempt.MaxScore > 0 &&
                    attempt.SubmittedAtUtc > since &&
                    attempt.Quiz.GroupId != null &&
                    attempt.Student.UserId != null)
                .Take(5000)
                .Select(attempt => new
                {
                    GroupId = attempt.Quiz.GroupId!.Value,
                    UserId = attempt.Student.UserId!,
                    Percent = attempt.Score!.Value * 100m / attempt.MaxScore
                })
                .ToListAsync(ct);

            var low = homework.Concat(quizzes)
                .GroupBy(item => (item.GroupId, item.UserId))
                .Select(group => new
                {
                    group.Key.GroupId,
                    group.Key.UserId,
                    Count = group.Count(),
                    Average = group.Average(item => item.Percent)
                })
                .Where(item => item.Count >= LowGradeMinItems && item.Average < LowGradePercent)
                .ToList();

            if (low.Count == 0)
            {
                return;
            }

            var groupIds = low.Select(item => item.GroupId).Distinct().ToList();

            // Only students who are still in the group.
            var active = (await db.GroupMembers
                .AsNoTracking()
                .Where(member =>
                    groupIds.Contains(member.GroupId) &&
                    member.Role == GroupRole.Student &&
                    member.Status == GroupMemberStatus.Active &&
                    !member.Group.IsArchived)
                .Select(member => new { member.GroupId, member.UserId })
                .ToListAsync(ct))
                .Select(member => (member.GroupId, member.UserId))
                .ToHashSet();

            var groups = await db.Groups
                .AsNoTracking()
                .Where(group => groupIds.Contains(group.Id))
                .Select(group => new { group.Id, group.WorkspaceId, group.Name })
                .ToDictionaryAsync(group => group.Id, ct);

            var names = await NamesAsync(low.Select(item => item.UserId));
            var month = WorkspaceTime.ToLocal(now).ToString("yyyyMM", CultureInfo.InvariantCulture);

            foreach (var item in low.Where(item => active.Contains((item.GroupId, item.UserId))))
            {
                var group = groups[item.GroupId];
                var name = names.GetValueOrDefault(item.UserId, "A student");
                var (owner, assistants) = await StaffAsync(group.WorkspaceId, group.Id);

                foreach (var staff in Staff(owner, assistants))
                {
                    await sender.OnceAsync(
                        $"lowgrade:{group.Id}:{month}:{item.UserId}:", staff, group.WorkspaceId,
                        NotificationType.StudentAlert,
                        $"{name} needs attention: low grades",
                        $"{name}'s average in {group.Name} is {item.Average:0}% over the last {item.Count} " +
                        $"marked quizzes and homework (below {LowGradePercent:0}%).",
                        $"/students");
                }
            }
        }

        // --- the cycle that just ended ---

        // Recurring groups bill on their renewal day; the others are looked
        // at monthly. Returns the cycle that ended most recently.
        private static (DateTime Start, DateTime End) LastCycle(Group group, DateTime now)
        {
            var interval = BillingCycle.IsRecurring(group.BillingInterval)
                ? group.BillingInterval
                : BillingInterval.Monthly;

            var next = BillingCycle.PeriodEndAfter(interval, group.RenewalDay, now);
            var end = BillingCycle.StartOf(interval, next);

            return (BillingCycle.StartOf(interval, end), end);
        }

        // --- earnings of each billing cycle (teacher; never the assistants) ---

        public async Task EarningsAsync()
        {
            var groups = await db.Groups
                .AsNoTracking()
                .Where(group => !group.IsArchived)
                .OrderBy(group => group.Id)
                .Take(Cap)
                .ToListAsync(ct);

            // An organization receives its teachers' money, so its owner is
            // told instead of the teacher.
            var organizationOwners = await (
                from workspace in db.Workspaces.AsNoTracking()
                where workspace.OrganizationId != null
                select new { workspace.Id, workspace.Organization!.OwnerUserId })
                .ToDictionaryAsync(row => row.Id, row => row.OwnerUserId, ct);

            foreach (var group in groups)
            {
                var (start, end) = LastCycle(group, now);
                var organizationOwner = organizationOwners.GetValueOrDefault(group.WorkspaceId);
                var recipient = organizationOwner ?? group.OwnerUserId;

                if (group.CreatedAtUtc >= end ||
                    await sender.HasAsync($"earnings:{group.Id}:{Stamp(end)}:", recipient))
                {
                    continue;
                }

                var totals = await db.GroupPayments
                    .AsNoTracking()
                    .Where(payment =>
                        payment.GroupId == group.Id &&
                        payment.Status == GroupPaymentStatus.Paid &&
                        payment.PaidAtUtc >= start &&
                        payment.PaidAtUtc < end)
                    .GroupBy(payment => 1)
                    .Select(item => new
                    {
                        Count = item.Count(),
                        Gross = item.Sum(payment => payment.AmountEgp),
                        Fee = item.Sum(payment => payment.PlatformFeeEgp)
                    })
                    .FirstOrDefaultAsync(ct);

                if (totals is null || totals.Count == 0)
                {
                    continue;
                }

                var held = group.PayoutUnlockedAtUtc is null
                    ? $" The earnings stay on hold until {group.MinStudentsForPayout} students have paid."
                    : string.Empty;

                // An organization's notice stays out of its teacher's history.
                await sender.OnceAsync(
                    $"earnings:{group.Id}:{Stamp(end)}:", recipient,
                    organizationOwner is null ? group.WorkspaceId : null,
                    NotificationType.Payment,
                    $"{group.Name}: earnings for the billing cycle",
                    $"{Day(start)} to {Day(end)}: {totals.Count} payment(s) brought in " +
                    $"{Egp(totals.Gross - totals.Fee)} after the platform fee (of {Egp(totals.Gross)} paid).{held}",
                    organizationOwner is null ? $"/groups/{group.Id}" : "/organization/earnings");
            }
        }

        // --- who has not paid 3 days after the billing date (assistants) ---

        public async Task UnpaidAsync()
        {
            var groups = await db.Groups
                .AsNoTracking()
                .Where(group =>
                    !group.IsArchived &&
                    group.SuspendedAtUtc == null &&
                    (group.BillingInterval == BillingInterval.Weekly ||
                     group.BillingInterval == BillingInterval.Monthly ||
                     group.BillingInterval == BillingInterval.Quarterly ||
                     group.BillingInterval == BillingInterval.Yearly))
                .OrderBy(group => group.Id)
                .Take(Cap)
                .ToListAsync(ct);

            foreach (var group in groups)
            {
                var (_, boundary) = LastCycle(group, now);

                if (now < boundary.AddDays(UnpaidAfterDays) ||
                    now >= boundary.AddDays(UnpaidUntilDays))
                {
                    continue;
                }

                var (_, assistants) = await StaffAsync(group.WorkspaceId, group.Id);

                if (assistants.Count == 0)
                {
                    continue;
                }

                var prefix = $"unpaid:{group.Id}:{Stamp(boundary)}:";

                var unpaid = await db.GroupMembers
                    .AsNoTracking()
                    .Where(member =>
                        member.GroupId == group.Id &&
                        member.Role == GroupRole.Student &&
                        member.Status == GroupMemberStatus.Active &&
                        member.JoinedAtUtc < boundary &&
                        (member.PaidUntilUtc == null || member.PaidUntilUtc <= boundary))
                    .Select(member => member.UserId)
                    .ToListAsync(ct);

                if (unpaid.Count == 0)
                {
                    continue;
                }

                var names = (await NamesAsync(unpaid)).Values.OrderBy(name => name).ToList();
                var shown = string.Join(", ", names.Take(8));
                var more = names.Count > 8 ? $" and {names.Count - 8} more" : string.Empty;

                foreach (var assistant in assistants)
                {
                    await sender.OnceAsync(
                        prefix, assistant, group.WorkspaceId, NotificationType.Payment,
                        $"{group.Name}: {names.Count} student(s) have not paid",
                        $"The billing date was {Day(boundary)} and these students have not paid yet: {shown}{more}.",
                        $"/groups/{group.Id}/members");
                }
            }
        }
    }
}
