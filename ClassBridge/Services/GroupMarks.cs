using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// The marks behind a group's performance bar: attendance, quizzes, homework
// and exercises of its active students. Only published marks count, and
// missed work is 0. Loaded for many groups at once; several groups' marks
// pool into one bar.
public sealed class GroupMarks
{
    public int Attended { get; private set; }

    public int Counted { get; private set; }

    public List<decimal> Quizzes { get; } = [];

    public List<decimal> Homework { get; } = [];

    public List<decimal> Exercises { get; } = [];

    // The active students' accounts, so pooled counts count each once.
    public HashSet<string> Students { get; } = [];

    public PerformanceSummary Summary() => PerformanceCalc.Build(
        Counted == 0 ? null : Attended * 100m / Counted, Quizzes, Homework, Exercises);

    public static GroupMarks Pool(IEnumerable<GroupMarks> parts)
    {
        var all = new GroupMarks();

        foreach (var part in parts)
        {
            all.Attended += part.Attended;
            all.Counted += part.Counted;
            all.Quizzes.AddRange(part.Quizzes);
            all.Homework.AddRange(part.Homework);
            all.Exercises.AddRange(part.Exercises);
            all.Students.UnionWith(part.Students);
        }

        return all;
    }

    // Marks for each of the groups (given with their workspaces). The caller
    // has checked that the viewer may see them.
    public static async Task<Dictionary<int, GroupMarks>> LoadAsync(
        ApplicationDbContext db, IReadOnlyCollection<(int GroupId, int WorkspaceId)> groups, DateTime now)
    {
        var groupIds = groups.Select(g => g.GroupId).Distinct().ToList();
        var workspaceIds = groups.Select(g => g.WorkspaceId).Distinct().ToList();
        var result = groupIds.ToDictionary(id => id, _ => new GroupMarks());

        var members = await db.GroupMembers
            .AsNoTracking()
            .Where(m => groupIds.Contains(m.GroupId) && m.Role == GroupRole.Student &&
                        m.Status == GroupMemberStatus.Active)
            .Select(m => new { m.GroupId, m.UserId })
            .ToListAsync();
        var userIds = members.Select(m => m.UserId).Distinct().ToList();

        foreach (var member in members)
        {
            result[member.GroupId].Students.Add(member.UserId);
        }

        var profiles = await db.Students
            .AsNoTracking()
            .Where(s => workspaceIds.Contains(s.WorkspaceId) && !s.IsArchived &&
                        s.UserId != null && userIds.Contains(s.UserId))
            .Select(s => new { s.Id, s.WorkspaceId, s.UserId })
            .ToListAsync();
        var profile = profiles.ToLookup(p => (p.WorkspaceId, p.UserId!), p => p.Id);

        // Each group's active students' profiles, which hold their marks.
        var students = groups
            .Distinct()
            .ToDictionary(
                g => g.GroupId,
                g => members.Where(m => m.GroupId == g.GroupId)
                    .SelectMany(m => profile[(g.WorkspaceId, m.UserId)])
                    .ToHashSet());
        var studentIds = students.Values.SelectMany(s => s).Distinct().ToList();

        if (studentIds.Count == 0)
        {
            return result;
        }

        // Attendance
        var groupKeys = groupIds.Select(id => (int?)id).ToList();
        var attendance = await (
            from r in db.AttendanceRecords.AsNoTracking()
            join s in db.ClassSessions.AsNoTracking() on r.SessionId equals s.Id
            where groupKeys.Contains(s.GroupId) && s.Status != Models.SessionStatus.Cancelled &&
                  studentIds.Contains(r.StudentId)
            group r by new { s.GroupId, r.StudentId, r.Status } into g
            select new { g.Key.GroupId, g.Key.StudentId, g.Key.Status, Count = g.Count() }).ToListAsync();

        foreach (var row in attendance)
        {
            var groupId = row.GroupId!.Value;
            if (!students[groupId].Contains(row.StudentId)) continue;

            var marks = result[groupId];
            if (row.Status is AttendanceStatus.Present or AttendanceStatus.Late)
            {
                marks.Attended += row.Count;
                marks.Counted += row.Count;
            }
            else if (row.Status == AttendanceStatus.Absent)
            {
                marks.Counted += row.Count;
            }
        }

        // Homework
        var assignments = await db.Assignments
            .AsNoTracking()
            .Where(a => groupKeys.Contains(a.GroupId) && a.IsPublished && !a.IsArchived)
            .Select(a => new { a.Id, a.GroupId, a.DueAtUtc, a.MaxScore, a.AllowLateSubmissions })
            .ToListAsync();

        var assignmentIds = assignments.Select(a => a.Id).ToList();
        var submissions = await db.HomeworkSubmissions
            .AsNoTracking()
            .Where(s => assignmentIds.Contains(s.AssignmentId) && studentIds.Contains(s.StudentId))
            .Select(s => new { s.AssignmentId, s.StudentId, s.Score, s.PublishedAtUtc })
            .ToListAsync();
        var bySubmission = submissions.ToLookup(s => (s.AssignmentId, s.StudentId));

        foreach (var a in assignments)
        {
            var marks = result[a.GroupId!.Value];

            foreach (var student in students[a.GroupId.Value])
            {
                var sub = bySubmission[(a.Id, student)].FirstOrDefault();

                if (sub is null)
                {
                    if (now > a.DueAtUtc && !a.AllowLateSubmissions)
                    {
                        marks.Homework.Add(0m);
                    }
                }
                else if (sub.PublishedAtUtc is not null && sub.Score is { } score && a.MaxScore > 0)
                {
                    marks.Homework.Add(score * 100m / a.MaxScore);
                }
            }
        }

        // Quizzes
        var quizzes = await db.Quizzes
            .AsNoTracking()
            .Where(q => groupKeys.Contains(q.GroupId) && q.IsPublished && !q.IsArchived)
            .Select(q => new { q.Id, q.GroupId, q.AvailableUntilUtc })
            .ToListAsync();

        var quizIds = quizzes.Select(q => q.Id).ToList();
        var attempts = await db.QuizAttempts
            .AsNoTracking()
            .Where(t => quizIds.Contains(t.QuizId) && studentIds.Contains(t.StudentId))
            .Select(t => new { t.QuizId, t.StudentId, t.Status, t.Score, t.MaxScore, t.PublishedAtUtc })
            .ToListAsync();
        var byAttempt = attempts.ToLookup(t => (t.QuizId, t.StudentId));

        foreach (var q in quizzes)
        {
            var marks = result[q.GroupId!.Value];
            var closed = now >= q.AvailableUntilUtc;

            foreach (var student in students[q.GroupId.Value])
            {
                var mine = byAttempt[(q.Id, student)].ToList();

                if (mine.Count == 0)
                {
                    if (closed)
                    {
                        marks.Quizzes.Add(0m);
                    }

                    continue;
                }

                var best = mine
                    .Where(t => t.Status == AttemptStatus.Graded && t.Score is not null && t.MaxScore > 0 &&
                                (t.PublishedAtUtc is not null || closed))
                    .Select(t => t.Score!.Value * 100m / t.MaxScore)
                    .DefaultIfEmpty(-1m)
                    .Max();

                if (best >= 0)
                {
                    marks.Quizzes.Add(best);
                }
            }
        }

        // Exercises (practice tries of the groups' interactive ebooks)
        var tries = await db.EbookAttempts
            .AsNoTracking()
            .Where(t => t.AssignmentId == null &&
                        t.Status == Models.EbookAttemptStatus.Graded &&
                        t.MaxScore > 0 &&
                        studentIds.Contains(t.StudentId) &&
                        groupKeys.Contains(t.Ebook.Material.Lesson.GroupId))
            .Select(t => new
            {
                t.Ebook.Material.Lesson.GroupId,
                t.EbookId,
                t.StudentId,
                Percent = t.Score * 100m / t.MaxScore
            })
            .ToListAsync();

        foreach (var best in tries
                     .Where(t => students[t.GroupId!.Value].Contains(t.StudentId))
                     .GroupBy(t => (GroupId: t.GroupId!.Value, t.EbookId, t.StudentId)))
        {
            result[best.Key.GroupId].Exercises.Add(best.Max(t => t.Percent));
        }

        return result;
    }
}
