using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using ClassBridge.Data;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// How a whole group is doing: the same four parts as a student's bar
// (attendance, quizzes, homework, exercises), pooled over every active
// student of the group. Only published marks count, and missed work is 0.
public sealed class GroupPerformanceService(
    IDbContextFactory<ApplicationDbContext> contextFactory,
    AuthenticationStateProvider authentication) : IGroupPerformanceGateway
{
    public async Task<PerformanceSummary?> GetAsync(int groupId)
    {
        var user = (await authentication.GetAuthenticationStateAsync()).User;
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);

        if (user.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(userId))
        {
            return null;
        }

        var now = DateTime.UtcNow;
        await using var db = await contextFactory.CreateDbContextAsync();

        var group = await db.Groups
            .AsNoTracking()
            .Where(g => g.Id == groupId)
            .Select(g => new { g.WorkspaceId, g.OwnerUserId })
            .FirstOrDefaultAsync();

        if (group is null)
        {
            return null;
        }

        var isStaff = group.OwnerUserId == userId ||
            await db.GroupMembers.AnyAsync(m =>
                m.GroupId == groupId && m.UserId == userId &&
                m.Role == GroupRole.Assistant && m.Status == GroupMemberStatus.Active);

        if (!isStaff)
        {
            return null;
        }

        var userIds = await db.GroupMembers
            .AsNoTracking()
            .Where(m => m.GroupId == groupId && m.Role == GroupRole.Student && m.Status == GroupMemberStatus.Active)
            .Select(m => m.UserId)
            .ToListAsync();

        var studentIds = await db.Students
            .AsNoTracking()
            .Where(s => s.WorkspaceId == group.WorkspaceId && !s.IsArchived &&
                        s.UserId != null && userIds.Contains(s.UserId))
            .Select(s => s.Id)
            .ToListAsync();

        if (studentIds.Count == 0)
        {
            return new PerformanceSummary();
        }

        // Attendance
        var attendanceRows = await (
            from r in db.AttendanceRecords.AsNoTracking()
            join s in db.ClassSessions.AsNoTracking() on r.SessionId equals s.Id
            where s.GroupId == groupId && s.Status != Models.SessionStatus.Cancelled &&
                  studentIds.Contains(r.StudentId)
            group r by r.Status into g
            select new { Status = g.Key, Count = g.Count() }).ToListAsync();

        var attended = attendanceRows
            .Where(r => r.Status is AttendanceStatus.Present or AttendanceStatus.Late).Sum(r => r.Count);
        var counted = attended + attendanceRows.Where(r => r.Status == AttendanceStatus.Absent).Sum(r => r.Count);

        // Homework
        var assignments = await db.Assignments
            .AsNoTracking()
            .Where(a => a.GroupId == groupId && a.IsPublished && !a.IsArchived)
            .Select(a => new { a.Id, a.DueAtUtc, a.MaxScore, a.AllowLateSubmissions })
            .ToListAsync();

        var assignmentIds = assignments.Select(a => a.Id).ToList();
        var submissions = await db.HomeworkSubmissions
            .AsNoTracking()
            .Where(s => assignmentIds.Contains(s.AssignmentId) && studentIds.Contains(s.StudentId))
            .Select(s => new { s.AssignmentId, s.StudentId, s.Score, s.PublishedAtUtc })
            .ToListAsync();

        var bySubmission = submissions.ToLookup(s => (s.AssignmentId, s.StudentId));
        var homework = new List<decimal>();

        foreach (var a in assignments)
        {
            foreach (var student in studentIds)
            {
                var sub = bySubmission[(a.Id, student)].FirstOrDefault();

                if (sub is null)
                {
                    if (now > a.DueAtUtc && !a.AllowLateSubmissions)
                    {
                        homework.Add(0m);
                    }
                }
                else if (sub.PublishedAtUtc is not null && sub.Score is { } score && a.MaxScore > 0)
                {
                    homework.Add(score * 100m / a.MaxScore);
                }
            }
        }

        // Quizzes
        var quizzes = await db.Quizzes
            .AsNoTracking()
            .Where(q => q.GroupId == groupId && q.IsPublished && !q.IsArchived)
            .Select(q => new { q.Id, q.AvailableUntilUtc })
            .ToListAsync();

        var quizIds = quizzes.Select(q => q.Id).ToList();
        var attempts = await db.QuizAttempts
            .AsNoTracking()
            .Where(t => quizIds.Contains(t.QuizId) && studentIds.Contains(t.StudentId))
            .Select(t => new { t.QuizId, t.StudentId, t.Status, t.Score, t.MaxScore, t.PublishedAtUtc })
            .ToListAsync();

        var byAttempt = attempts.ToLookup(t => (t.QuizId, t.StudentId));
        var quizMarks = new List<decimal>();

        foreach (var q in quizzes)
        {
            var closed = now >= q.AvailableUntilUtc;

            foreach (var student in studentIds)
            {
                var mine = byAttempt[(q.Id, student)].ToList();

                if (mine.Count == 0)
                {
                    if (closed)
                    {
                        quizMarks.Add(0m);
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
                    quizMarks.Add(best);
                }
            }
        }

        // Exercises (practice tries of the group's interactive ebooks)
        var exerciseMarks = (await db.EbookAttempts
                .AsNoTracking()
                .Where(t => t.AssignmentId == null &&
                            t.Status == Models.EbookAttemptStatus.Graded &&
                            t.MaxScore > 0 &&
                            studentIds.Contains(t.StudentId) &&
                            t.Ebook.Material.Lesson.GroupId == groupId)
                .Select(t => new { t.EbookId, t.StudentId, Percent = t.Score * 100m / t.MaxScore })
                .ToListAsync())
            .GroupBy(t => (t.EbookId, t.StudentId))
            .Select(g => g.Max(t => t.Percent))
            .ToList();

        return PerformanceCalc.Build(
            counted == 0 ? null : attended * 100m / counted,
            quizMarks, homework, exerciseMarks);
    }
}
