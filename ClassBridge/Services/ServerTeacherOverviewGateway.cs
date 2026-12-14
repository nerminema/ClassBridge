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

        return result;
    }
}
