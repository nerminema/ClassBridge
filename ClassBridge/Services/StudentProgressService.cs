using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using ClassBridge.Data;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// A student's homework, quizzes and grades across every group they are in
// (plus work a teacher gave to the whole workspace). Read only. Grades
// follow the same visibility rule as the homework and quiz pages: hidden
// until the teacher publishes them, and quiz results also once the quiz
// closes. Locked groups (subscription ended, or suspended) still show the
// list and the student's own grades, but the items open the payment prompt.
public sealed class StudentProgressService(IDbContextFactory<ApplicationDbContext> contextFactory)
{
    public Task<StudentProgressResponse> GetAsync(ClaimsPrincipal user) =>
        ReadProgressAsync(StudentAccess.GetUserId(user));

    public async Task<List<FamilyChild>> GetFamilyAsync(ClaimsPrincipal user)
    {
        var parent = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (user.Identity?.IsAuthenticated != true || !user.IsInRole(AppRoles.Parent) ||
            string.IsNullOrWhiteSpace(parent)) throw new UnauthorizedAccessException();

        await using var db = await contextFactory.CreateDbContextAsync();
        if (!await db.Users.AnyAsync(u => u.Id == parent && !u.IsDisabled))
            throw new UnauthorizedAccessException();

        // Resolve every child on the server. The browser never supplies a student ID.
        var linked = db.Users.AsNoTracking().Where(u => u.ParentUserId == parent &&
            u.ParentLinkStatus == ParentLinks.Confirmed && !u.IsDisabled);
        var profiles = await (from child in linked
                              join s in db.Students.AsNoTracking() on child.Id equals s.UserId
                              where !s.IsArchived
                              orderby s.FullName, s.Id
                              select new { child.Id, s.FullName, ProfileId = s.Id }).ToListAsync();
        var ids = profiles.Select(x => x.ProfileId).ToList();
        var records = await (from r in db.AttendanceRecords.AsNoTracking()
                             join session in db.ClassSessions.AsNoTracking() on r.SessionId equals session.Id
                             where ids.Contains(r.StudentId) && session.Status != Models.SessionStatus.Cancelled
                             orderby session.StartsAtUtc descending
                             select new { r.StudentId, session.Title, session.StartsAtUtc, r.Status, session.WorkspaceId,
                                 session.Workspace.Name, session.Workspace.TimeZoneId, session.Workspace.AttendanceThreshold }).ToListAsync();

        var family = new List<FamilyChild>();
        foreach (var child in profiles.GroupBy(x => x.Id))
        {
            var progress = await ReadProgressAsync(child.Key);
            if (!await linked.AnyAsync(u => u.Id == child.Key)) continue;
            foreach (var quiz in progress.Quizzes) quiz.InProgressAttemptId = null;
            // A parent sees which exercises were done, never the marks.
            foreach (var exercise in progress.Exercises) exercise.Score = exercise.MaxScore = null;
            var childIds = child.Select(x => x.ProfileId).ToHashSet();
            var sessions = records.Where(r => childIds.Contains(r.StudentId))
                .Select(r => new FamilySession(r.Title, Utc(r.StartsAtUtc), r.Status,
                    r.WorkspaceId, r.Name, r.TimeZoneId, r.AttendanceThreshold)).ToList();
            family.Add(new FamilyChild(child.First().FullName, child.First().ProfileId, progress, sessions)
            {
                Payments = await FamilyPaymentReader.ReadAsync(db, parent, child.Key, child.First().FullName)
            });
        }

        // A child who registered on their own has no student profile until they
        // join a group or a teacher adds them. The link still counts, so list
        // them (with placeholder ids) instead of "No confirmed links yet".
        var withProfile = profiles.Select(x => x.Id).ToHashSet();
        var accounts = await linked.OrderBy(u => u.CreatedAtUtc).ThenBy(u => u.Id)
            .Select(u => new { u.Id, u.FullName }).ToListAsync();
        var placeholder = 0;
        foreach (var account in accounts.Where(u => !withProfile.Contains(u.Id)))
        {
            family.Add(new FamilyChild(
                string.IsNullOrWhiteSpace(account.FullName) ? "Student" : account.FullName,
                --placeholder, new StudentProgressResponse { ServerNowUtc = DateTime.UtcNow }, []));
        }
        return family;
    }

    private async Task<StudentProgressResponse> ReadProgressAsync(string userId)
    {
        var now = DateTime.UtcNow;

        await using var context = await contextFactory.CreateDbContextAsync();

        var memberships = await context.GroupMembers
            .AsNoTracking()
            .Where(member =>
                member.UserId == userId &&
                member.Role == GroupRole.Student &&
                member.Status == GroupMemberStatus.Active &&
                !member.Group.IsArchived)
            .Select(member => new
            {
                member.GroupId,
                member.Group.Name,
                member.Group.WorkspaceId,
                member.PaidUntilUtc,
                Suspended = member.Group.SuspendedAtUtc != null
            })
            .ToListAsync();

        // Student profiles: the gradebook links work to these, not to logins.
        var profiles = await context.Students
            .AsNoTracking()
            .Where(student => student.UserId == userId && !student.IsArchived)
            .Select(student => new { student.Id, student.WorkspaceId })
            .ToListAsync();

        var groupIds = memberships.Select(m => m.GroupId).ToList();
        var workspaceIds = profiles.Select(p => p.WorkspaceId).Distinct().ToList();
        var studentIds = profiles.Select(p => p.Id).ToList();

        // Work for the whole workspace shows as "All groups" in that workspace,
        // and is open while the student is paid up in any group there.
        var workspaceNames = await context.Workspaces
            .AsNoTracking()
            .Where(w => workspaceIds.Contains(w.Id))
            .Select(w => new { w.Id, w.Name })
            .ToDictionaryAsync(w => w.Id, w => w.Name);

        var groups = new Dictionary<(int WorkspaceId, int GroupId), StudentProgressGroup>();

        foreach (var m in memberships.OrderBy(m => m.Name))
        {
            groups[(m.WorkspaceId, m.GroupId)] = new StudentProgressGroup
            {
                GroupId = m.GroupId,
                GroupName = m.Name,
                IsLocked = m.Suspended || GroupBilling.IsLapsed(GroupRole.Student, m.PaidUntilUtc, now)
            };
        }

        StudentProgressGroup GroupFor(int workspaceId, int? groupId)
        {
            var key = (workspaceId, groupId ?? 0);
            if (groups.TryGetValue(key, out var found)) return found;

            var open = memberships.Any(m => m.WorkspaceId == workspaceId && !m.Suspended &&
                                            !GroupBilling.IsLapsed(GroupRole.Student, m.PaidUntilUtc, now));
            var created = new StudentProgressGroup
            {
                GroupId = 0,
                GroupName = workspaceNames.TryGetValue(workspaceId, out var ws) ? $"All groups · {ws}" : "All groups",
                IsLocked = !open
            };
            groups[key] = created;
            return created;
        }

        // ---------------------------------------------------------- homework
        var assignments = await context.Assignments
            .AsNoTracking()
            .Where(a => a.IsPublished && !a.IsArchived &&
                        ((a.GroupId != null && groupIds.Contains(a.GroupId.Value)) ||
                         (a.GroupId == null && workspaceIds.Contains(a.WorkspaceId))))
            .Select(a => new
            {
                a.Id, a.WorkspaceId, a.GroupId, a.Title, a.DueAtUtc, a.MaxScore,
                a.AllowLateSubmissions, a.LatePenaltyPercent
            })
            .ToListAsync();

        var assignmentIds = assignments.Select(a => a.Id).ToList();
        var submissions = await context.HomeworkSubmissions
            .AsNoTracking()
            .Where(s => assignmentIds.Contains(s.AssignmentId) && studentIds.Contains(s.StudentId))
            .Select(s => new { s.AssignmentId, s.SubmittedAtUtc, s.Score, s.TeacherFeedback, s.PublishedAtUtc })
            .ToListAsync();

        var homework = new List<StudentHomeworkListItem>();

        foreach (var a in assignments)
        {
            var group = GroupFor(a.WorkspaceId, a.GroupId);
            var sub = submissions.FirstOrDefault(s => s.AssignmentId == a.Id);
            var due = Utc(a.DueAtUtc);

            var item = new StudentHomeworkListItem
            {
                Id = a.Id,
                GroupId = group.GroupId,
                GroupName = group.GroupName,
                IsLocked = group.IsLocked,
                Title = a.Title,
                DueAtUtc = due,
                MaxScore = a.MaxScore,
                AllowLateSubmissions = a.AllowLateSubmissions,
                LatePenaltyPercent = a.LatePenaltyPercent
            };

            group.HomeworkAssigned++;

            if (sub is null)
            {
                item.Status = now <= due
                    ? (due - now <= TimeSpan.FromDays(StudentWorkStatus.DueSoonDays) ? StudentWorkStatus.DueSoon : StudentWorkStatus.ToDo)
                    : (a.AllowLateSubmissions ? StudentWorkStatus.Overdue : StudentWorkStatus.Missed);

                if (item.Status == StudentWorkStatus.Missed) group.HomeworkMissed++;
                else group.HomeworkOpen++;
            }
            else
            {
                group.HomeworkSubmitted++;
                item.SubmittedAtUtc = Utc(sub.SubmittedAtUtc);
                item.WasLate = sub.SubmittedAtUtc > a.DueAtUtc;

                if (sub.PublishedAtUtc is not null && sub.Score is { } score)
                {
                    item.Status = StudentWorkStatus.Graded;
                    item.Score = score;
                    group.Grades.Add(new StudentGradeItem
                    {
                        Type = "Homework",
                        ItemId = a.Id,
                        Title = a.Title,
                        DateUtc = Utc(sub.PublishedAtUtc.Value),
                        Score = score,
                        MaxScore = a.MaxScore,
                        Percent = Percent(score, a.MaxScore),
                        WasLate = item.WasLate,
                        Feedback = sub.TeacherFeedback
                    });
                }
                else
                {
                    item.Status = StudentWorkStatus.Submitted;
                }
            }

            homework.Add(item);
        }

        // ----------------------------------------------------------- quizzes
        var quizzes = await context.Quizzes
            .AsNoTracking()
            .Where(q => q.IsPublished && !q.IsArchived &&
                        ((q.GroupId != null && groupIds.Contains(q.GroupId.Value)) ||
                         (q.GroupId == null && workspaceIds.Contains(q.WorkspaceId))))
            .Select(q => new
            {
                q.Id, q.WorkspaceId, q.GroupId, q.Title, q.AvailableFromUtc, q.AvailableUntilUtc,
                q.DurationMinutes, q.MaxAttempts, q.PassingPercent,
                HasQuestions = context.QuizQuestions.Any(question => question.QuizId == q.Id)
            })
            .ToListAsync();

        var quizIds = quizzes.Select(q => q.Id).ToList();
        var attempts = await context.QuizAttempts
            .AsNoTracking()
            .Where(t => quizIds.Contains(t.QuizId) && studentIds.Contains(t.StudentId))
            .ToListAsync();

        var quizItems = new List<StudentQuizListItem>();

        foreach (var q in quizzes)
        {
            var group = GroupFor(q.WorkspaceId, q.GroupId);
            var mine = attempts.Where(t => t.QuizId == q.Id).ToList();
            var from = Utc(q.AvailableFromUtc);
            var until = Utc(q.AvailableUntilUtc);
            var closed = now >= until;

            var item = new StudentQuizListItem
            {
                Id = q.Id,
                GroupId = group.GroupId,
                GroupName = group.GroupName,
                IsLocked = group.IsLocked,
                Title = q.Title,
                AvailableFromUtc = from,
                AvailableUntilUtc = until,
                DurationMinutes = q.DurationMinutes,
                MaxAttempts = q.MaxAttempts,
                AttemptsUsed = mine.Count,
                PassingPercent = q.PassingPercent,
                Flagged = mine.Any(t => t.FlaggedAtUtc is not null)
            };

            group.QuizzesAssigned++;

            // An attempt still running (the quiz page closes expired ones).
            var running = mine.FirstOrDefault(t =>
                t.Status == AttemptStatus.InProgress &&
                now <= StudentWorkService.DeadlineOf(t.StartedAtUtc, new Models.Quiz
                {
                    DurationMinutes = q.DurationMinutes,
                    AvailableUntilUtc = q.AvailableUntilUtc
                }) + StudentWorkService.Grace);

            // Best published result, same rule as the quiz page.
            var best = mine
                .Where(t => t.Status == AttemptStatus.Graded && t.Score is not null &&
                            (t.PublishedAtUtc is not null || closed))
                .OrderByDescending(t => t.MaxScore > 0 ? t.Score!.Value / t.MaxScore : 0)
                .ThenBy(t => t.Id)
                .FirstOrDefault();

            if (best is not null)
            {
                var pct = Percent(best.Score!.Value, best.MaxScore);
                item.Status = StudentWorkStatus.Graded;
                item.Score = best.Score;
                item.MaxScore = best.MaxScore;
                item.Percent = pct;
                item.Passed = best.MaxScore > 0 ? Math.Round(best.Score.Value / best.MaxScore * 100, 1) >= best.PassingPercent : null;

                group.Grades.Add(new StudentGradeItem
                {
                    Type = "Quiz",
                    ItemId = q.Id,
                    Title = q.Title,
                    DateUtc = Utc(best.SubmittedAtUtc ?? best.StartedAtUtc),
                    Score = best.Score.Value,
                    MaxScore = best.MaxScore,
                    Percent = pct,
                    Passed = item.Passed
                });
            }

            if (running is not null)
            {
                item.Status = StudentWorkStatus.InProgress;
                item.InProgressAttemptId = running.Id;
            }
            else if (best is null)
            {
                // No result to show yet. Taken: waiting for marking or for the
                // teacher to publish. Not taken: upcoming, open or missed.
                item.Status =
                    mine.Count > 0 ? StudentWorkStatus.Submitted :
                    now < from ? StudentWorkStatus.Upcoming :
                    !closed ? StudentWorkStatus.Open :
                    StudentWorkStatus.Missed;
            }

            item.CanRetake = !item.IsLocked && now >= from && !closed &&
                q.HasQuestions && mine.Count > 0 &&
                StudentWorkService.RetakeBlockReason(mine, q.MaxAttempts) is null;

            if (mine.Count > 0) group.QuizzesTaken++;
            else if (item.Status == StudentWorkStatus.Missed) group.QuizzesMissed++;
            if (item.CanRetake || item.Status is StudentWorkStatus.Open or StudentWorkStatus.InProgress) group.QuizzesOpen++;

            quizItems.Add(item);
        }

        // --------------------------------------------------------- exercises
        // Interactive ebooks the student can open: published, ready, in a
        // lesson of their groups (or of the whole workspace).
        var ebooks = await context.Ebooks
            .AsNoTracking()
            .Where(e => e.IsPublished && e.Status == Models.EbookStatus.Ready &&
                        e.Material.IsPublished && !e.Material.Lesson.IsArchived &&
                        ((e.Material.Lesson.GroupId != null && groupIds.Contains(e.Material.Lesson.GroupId.Value)) ||
                         (e.Material.Lesson.GroupId == null && workspaceIds.Contains(e.WorkspaceId))))
            .Select(e => new
            {
                e.Id, e.WorkspaceId, e.Material.Title, GroupId = e.Material.Lesson.GroupId
            })
            .ToListAsync();

        var ebookIds = ebooks.Select(e => e.Id).ToList();
        var tries = await context.EbookAttempts
            .AsNoTracking()
            .Where(t => ebookIds.Contains(t.EbookId) && studentIds.Contains(t.StudentId) && t.AssignmentId == null)
            .Select(t => new
            {
                t.EbookId, t.Status, t.SubmittedAtUtc, t.Score, t.MaxScore,
                Started = t.Answers.Any(a => a.Text != null && a.Text != "")
            })
            .ToListAsync();

        // Pages already handed in as homework count as done here too; the
        // mark stays with the homework.
        var handedIn = await context.EbookAttempts
            .AsNoTracking()
            .Where(t => ebookIds.Contains(t.EbookId) && studentIds.Contains(t.StudentId) &&
                        t.AssignmentId != null && t.SubmittedAtUtc != null)
            .Select(t => new { t.EbookId, t.SubmittedAtUtc })
            .ToListAsync();

        var exercises = new List<StudentExerciseItem>();

        foreach (var e in ebooks)
        {
            var group = GroupFor(e.WorkspaceId, e.GroupId);
            var mine = tries.Where(t => t.EbookId == e.Id).ToList();
            var submitted = mine.Where(t => t.Status != Models.EbookAttemptStatus.InProgress).ToList();
            var best = submitted
                .Where(t => t.Status == Models.EbookAttemptStatus.Graded && t.MaxScore > 0)
                .OrderByDescending(t => t.Score / t.MaxScore)
                .FirstOrDefault();

            var homeworkAt = submitted.Count > 0 || mine.Any(t => t.Started)
                ? null
                : handedIn.Where(t => t.EbookId == e.Id).Max(t => t.SubmittedAtUtc);

            exercises.Add(new StudentExerciseItem
            {
                EbookId = e.Id,
                GroupId = group.GroupId,
                GroupName = group.GroupName,
                IsLocked = group.IsLocked,
                Title = e.Title,
                Status = submitted.Count > 0 || homeworkAt is not null ? StudentExerciseStatus.Done
                    : mine.Any(t => t.Started) ? StudentExerciseStatus.InProgress
                    : StudentExerciseStatus.NotStarted,
                TriesDone = submitted.Count,
                DoneAtUtc = submitted.Count == 0
                    ? (homeworkAt is { } at ? Utc(at) : null)
                    : Utc(submitted.Max(t => t.SubmittedAtUtc ?? DateTime.UtcNow)),
                Score = best?.Score,
                MaxScore = best?.MaxScore
            });
        }

        // ----------------------------------------------------------- summary
        foreach (var group in groups.Values)
        {
            var hw = group.Grades.Where(g => g.Type == "Homework").ToList();
            var qz = group.Grades.Where(g => g.Type == "Quiz").ToList();
            group.HomeworkAveragePercent = hw.Count == 0 ? null : Math.Round(hw.Average(g => g.Percent), 1);
            group.QuizAveragePercent = qz.Count == 0 ? null : Math.Round(qz.Average(g => g.Percent), 1);
            group.OverallPercent = group.Grades.Count == 0 ? null : Math.Round(group.Grades.Average(g => g.Percent), 1);
            group.Grades = group.Grades.OrderByDescending(g => g.DateUtc).ToList();
        }

        // ------------------------------------------------------- performance
        // "Last month" is everything that was due before this month began.
        var today = WorkspaceTime.ToLocal(now);
        var monthStart = WorkspaceTime.ToUtc(new DateTime(today.Year, today.Month, 1));

        var attendanceRows = await (
            from r in context.AttendanceRecords.AsNoTracking()
            join session in context.ClassSessions.AsNoTracking() on r.SessionId equals session.Id
            where studentIds.Contains(r.StudentId) && session.Status != Models.SessionStatus.Cancelled
            group r by new { r.Status, Earlier = session.StartsAtUtc < monthStart } into g
            select new { g.Key.Status, g.Key.Earlier, Count = g.Count() }).ToListAsync();

        PerformanceSummary Performance(DateTime before)
        {
            var past = before < DateTime.MaxValue;
            var rows = attendanceRows.Where(r => !past || r.Earlier).ToList();
            var attended = rows
                .Where(r => r.Status is AttendanceStatus.Present or AttendanceStatus.Late)
                .Sum(r => r.Count);
            var counted = attended + rows
                .Where(r => r.Status == AttendanceStatus.Absent)
                .Sum(r => r.Count);

            var quizDue = quizItems.Where(q => q.AvailableUntilUtc < before).ToList();
            var quizMarks = quizDue
                .Where(q => q.Status == StudentWorkStatus.Graded && q.Percent is not null)
                .Select(q => q.Percent!.Value)
                .Concat(quizDue.Where(q => q.Status == StudentWorkStatus.Missed).Select(_ => 0m))
                .ToList();

            var homeworkDue = homework.Where(h => h.DueAtUtc < before).ToList();
            var homeworkMarks = homeworkDue
                .Where(h => h.Status == StudentWorkStatus.Graded && h.Score is not null && h.MaxScore > 0)
                .Select(h => h.Score!.Value * 100m / h.MaxScore)
                .Concat(homeworkDue.Where(h => h.Status == StudentWorkStatus.Missed).Select(_ => 0m))
                .ToList();

            var exerciseMarks = exercises
                .Where(x => x.Score is not null && x.MaxScore > 0 && (!past || x.DoneAtUtc < before))
                .Select(x => x.Score!.Value * 100m / x.MaxScore!.Value)
                .ToList();

            return PerformanceCalc.Build(
                counted == 0 ? null : attended * 100m / counted,
                quizMarks, homeworkMarks, exerciseMarks);
        }

        var performance = Performance(DateTime.MaxValue);
        performance.PreviousPercent = Performance(monthStart).Percent;

        return new StudentProgressResponse
        {
            Performance = performance,
            ServerNowUtc = now,
            Groups = groups.Values
                .OrderBy(g => g.GroupId == 0)
                .ThenBy(g => g.GroupName)
                .ToList(),
            Homework = homework
                .OrderBy(h => Rank(h.Status))
                .ThenBy(h => h.Status is StudentWorkStatus.Graded or StudentWorkStatus.Submitted or StudentWorkStatus.Missed
                    ? -h.DueAtUtc.Ticks : h.DueAtUtc.Ticks)
                .ToList(),
            Quizzes = quizItems
                .OrderBy(q => Rank(q.Status))
                .ThenBy(q => q.Status is StudentWorkStatus.Upcoming or StudentWorkStatus.Open or StudentWorkStatus.InProgress
                    ? q.AvailableUntilUtc.Ticks : -q.AvailableUntilUtc.Ticks)
                .ToList(),
            // To do first (started ones before new ones), then the finished.
            Exercises = exercises
                .OrderBy(x => x.Status switch
                {
                    StudentExerciseStatus.InProgress => 0,
                    StudentExerciseStatus.NotStarted => 1,
                    _ => 2
                })
                .ThenBy(x => x.GroupName)
                .ThenBy(x => x.Title)
                .ToList()
        };
    }

    // What needs attention first.
    private static int Rank(string status) => status switch
    {
        StudentWorkStatus.InProgress => 0,
        StudentWorkStatus.Overdue => 1,
        StudentWorkStatus.DueSoon => 2,
        StudentWorkStatus.Open => 3,
        StudentWorkStatus.ToDo => 4,
        StudentWorkStatus.Upcoming => 5,
        StudentWorkStatus.Submitted => 6,
        StudentWorkStatus.Graded => 7,
        _ => 8
    };

    private static decimal Percent(decimal score, decimal max) =>
        max <= 0 ? 0 : Math.Round(score / max * 100, 1);

    private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
