using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// The teacher dashboard, for all groups or the ones the teacher picked.
public sealed class ServerTeacherOverviewGateway(
    IDbContextFactory<ApplicationDbContext> contextFactory,
    AssignmentService assignments,
    QuizService quizzes,
    SessionService sessions,
    QuizQuestionService questions,
    AttendanceService attendance,
    AuthenticationStateProvider authentication) : ITeacherOverviewGateway
{
    public async Task<TeacherOverview> GetAsync(List<int> groupIds, int limit)
    {
        var user = (await authentication.GetAuthenticationStateAsync()).User;
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (userId is null || !user.IsInRole(AppRoles.Teacher)) throw new UnauthorizedAccessException();

        await using var context = await contextFactory.CreateDbContextAsync();
        var workspaceId = await context.Workspaces
            .Where(w => w.IsActive && w.OwnerUserId == userId)
            .OrderBy(w => w.Id)
            .Select(w => (int?)w.Id)
            .FirstOrDefaultAsync() ?? throw new UnauthorizedAccessException();

        // Only this teacher's own groups count, whatever was asked for.
        var chosen = await context.Groups
            .Where(g => g.WorkspaceId == workspaceId && groupIds.Contains(g.Id))
            .Select(g => g.Id)
            .ToListAsync();
        var all = chosen.Count == 0;
        var result = new TeacherOverview();

        var students = new HashSet<int>();
        foreach (var groupId in all ? [(int?)null] : chosen.Select(id => (int?)id))
        {
            students.UnionWith(await GroupAccess.ExpectedStudents(context, workspaceId, groupId)
                .Select(s => s.Id).ToListAsync());
        }
        result.Students = students.Count;

        foreach (var groupId in all ? [(int?)null] : chosen.Select(id => (int?)id))
        {
            var work = await assignments.GetAssignmentsAsync(user, null, 1, groupId);
            result.AssignmentCount += work.TotalCount;
            result.Assignments.AddRange(work.Items.Take(limit));

            var tests = await quizzes.GetQuizzesAsync(user, null, null, 1, groupId);
            result.QuizCount += tests.TotalCount;
            result.Quizzes.AddRange(tests.Items.Take(limit));
        }
        result.Assignments = result.Assignments.OrderByDescending(a => a.DueAtUtc).Take(limit).ToList();
        result.Quizzes = result.Quizzes.OrderByDescending(q => q.AvailableUntilUtc).Take(limit).ToList();

        var now = DateTime.UtcNow;
        result.NextSession = (await sessions.GetSessionsAsync(user, now, now.AddDays(7), null))
            .Where(s => !s.IsCancelled && s.StartsAtUtc >= now && (all || chosen.Contains(s.GroupId ?? 0)))
            .MinBy(s => s.StartsAtUtc);
        result.Missed = await questions.GetMostMissedAsync(user, limit > 3 ? 10 : 5, chosen);

        // Late counts as attended; excused sessions are left out.
        var marks = await (from record in context.AttendanceRecords
                           join session in context.ClassSessions on record.SessionId equals session.Id
                           where record.WorkspaceId == workspaceId &&
                                 session.Status != SessionStatus.Cancelled &&
                                 (all || (session.GroupId != null && chosen.Contains(session.GroupId.Value))) &&
                                 record.Status != AttendanceStatus.Excused
                           group record by record.Status into g
                           select new { g.Key, Count = g.Count() }).ToListAsync();
        var counted = marks.Sum(m => m.Count);
        if (counted > 0)
        {
            var attended = counted - marks.Where(m => m.Key == AttendanceStatus.Absent).Sum(m => m.Count);
            result.AttendancePercent = Math.Round(100m * attended / counted, 1);
        }

        var quizScores = await context.QuizAttempts
            .Where(a => a.WorkspaceId == workspaceId && a.PublishedAtUtc != null &&
                        a.Score != null && a.MaxScore > 0 &&
                        (all || (a.Quiz.GroupId != null && chosen.Contains(a.Quiz.GroupId.Value))))
            .Select(a => new { Score = (decimal)a.Score!, Max = (decimal)a.MaxScore })
            .ToListAsync();
        var homeworkScores = await context.HomeworkSubmissions
            .Where(s => s.Assignment.WorkspaceId == workspaceId && s.PublishedAtUtc != null &&
                        s.Score != null && s.Assignment.MaxScore > 0 &&
                        (all || (s.Assignment.GroupId != null && chosen.Contains(s.Assignment.GroupId.Value))))
            .Select(s => new { Score = (decimal)s.Score!, Max = (decimal)s.Assignment.MaxScore })
            .ToListAsync();
        var scores = quizScores.Concat(homeworkScores).ToList();
        if (scores.Count > 0)
        {
            result.GradePercent = Math.Round(scores.Average(s => s.Score * 100 / s.Max), 1);
        }

        // Video lessons are left out: students mark those themselves.
        result.Unmarked = (await attendance.GetSessionsAsync(user, now.AddDays(-30), now, null))
            .Where(s => !s.IsCancelled && !s.IsLessonAttendance && s.MarkedCount == 0 && s.StudentCount > 0 &&
                        (all || chosen.Contains(s.GroupId ?? 0)))
            .Select(s => new TeacherTodo(s.SessionId, s.Title, s.GroupName, s.StartsAtUtc, s.StudentCount))
            .ToList();

        var waiting = await context.HomeworkSubmissions
            .Where(s => s.Assignment.WorkspaceId == workspaceId && s.Score == null &&
                        (all || (s.Assignment.GroupId != null && chosen.Contains(s.Assignment.GroupId.Value))))
            .GroupBy(s => new { s.AssignmentId, s.Assignment.Title, s.Assignment.DueAtUtc })
            .Select(g => new { g.Key.AssignmentId, g.Key.Title, g.Key.DueAtUtc, Count = g.Count(), First = g.Min(s => s.StudentId) })
            .ToListAsync();
        result.ToGrade = waiting.OrderBy(w => w.DueAtUtc)
            .Select(w => new TeacherTodo(w.AssignmentId, w.Title, null, w.DueAtUtc, w.Count, w.First))
            .ToList();

        var exams = await context.QuizAttempts
            .Where(a => a.WorkspaceId == workspaceId && a.Status == AttemptStatus.AwaitingMarking &&
                        (all || (a.Quiz.GroupId != null && chosen.Contains(a.Quiz.GroupId.Value))))
            .GroupBy(a => new { a.QuizId, a.Quiz.Title, a.Quiz.AvailableUntilUtc })
            .Select(g => new { g.Key.QuizId, g.Key.Title, g.Key.AvailableUntilUtc, Count = g.Count(), First = g.Min(a => a.Id) })
            .ToListAsync();
        result.Exams = exams.OrderBy(e => e.AvailableUntilUtc)
            .Select(e => new TeacherTodo(e.QuizId, e.Title, null, e.AvailableUntilUtc, e.Count, e.First))
            .ToList();

        result.Unpublished = await context.HomeworkSubmissions
            .CountAsync(s => s.Assignment.WorkspaceId == workspaceId && s.Score != null &&
                             s.PublishedAtUtc == null &&
                             (all || (s.Assignment.GroupId != null && chosen.Contains(s.Assignment.GroupId.Value))));

        var soon = now.AddDays(7);
        var ending = await context.GroupMembers
            .Where(m => m.Group.WorkspaceId == workspaceId && !m.Group.IsArchived &&
                        m.Role == GroupRole.Student && m.Status == GroupMemberStatus.Active &&
                        m.PaidUntilUtc > now && m.PaidUntilUtc <= soon &&
                        (all || chosen.Contains(m.GroupId)))
            .Select(m => new { m.GroupId, m.Group.Name, Until = m.PaidUntilUtc!.Value })
            .ToListAsync();
        result.Ending = ending.GroupBy(m => new { m.GroupId, m.Name })
            .Select(g => new TeacherTodo(g.Key.GroupId, g.Key.Name, null, g.Min(m => m.Until), g.Count()))
            .OrderBy(t => t.WhenUtc)
            .ToList();

        return result;
    }
}
