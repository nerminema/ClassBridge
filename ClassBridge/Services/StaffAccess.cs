using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// Who may create and mark teaching work (quizzes, the question bank,
// assignments, lessons and materials) and where.
// The teacher who owns the workspace may use all of it. An assistant may
// use only the work of the groups they are an active assistant of, and
// never work for the whole workspace (no group).
public sealed record StaffScope(
    string UserId,
    int WorkspaceId,
    bool IsOwner,
    List<int> GroupIds)
{
    public bool Covers(int? groupId) =>
        IsOwner || (groupId is { } id && GroupIds.Contains(id));

    // Use before saving work for a group.
    public void EnsureCovers(int? groupId)
    {
        if (!Covers(groupId))
        {
            throw new ValidationException(groupId is null
                ? "Choose one of your groups. Only the teacher can make work for all students."
                : "You are not an assistant of that group.");
        }
    }
}

public static class StaffAccess
{
    public static async Task<StaffScope> ResolveAsync(
        ApplicationDbContext context,
        ClaimsPrincipal user)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);

        if (user.Identity?.IsAuthenticated != true ||
            string.IsNullOrWhiteSpace(userId))
        {
            throw new UnauthorizedAccessException();
        }

        if (user.IsInRole(AppRoles.Teacher))
        {
            // The teacher's first active owned workspace.
            var workspaceId = await context.Workspaces
                .Where(workspace =>
                    workspace.IsActive &&
                    workspace.OwnerUserId == userId &&
                    workspace.Members.Any(member =>
                        member.UserId == userId &&
                        member.IsActive))
                .OrderBy(workspace => workspace.Id)
                .Select(workspace => (int?)workspace.Id)
                .FirstOrDefaultAsync();

            return new StaffScope(
                userId,
                workspaceId ?? throw new UnauthorizedAccessException(
                    "No accessible workspace was found."),
                true,
                []);
        }

        if (user.IsInRole(AppRoles.Assistant))
        {
            var groups = await context.GroupMembers
                .AsNoTracking()
                .Where(member =>
                    member.UserId == userId &&
                    member.Role == GroupRole.Assistant &&
                    member.Status == GroupMemberStatus.Active &&
                    !member.Group.IsArchived &&
                    member.Group.Workspace.IsActive)
                .Select(member => new { member.GroupId, member.Group.WorkspaceId })
                .ToListAsync();

            if (groups.Count == 0)
            {
                throw new UnauthorizedAccessException(
                    "You are not an assistant of any group.");
            }

            // Same rule as attendance: an assistant of several teachers
            // works in the first workspace.
            var workspaceId = groups.Min(group => group.WorkspaceId);

            return new StaffScope(
                userId,
                workspaceId,
                false,
                groups.Where(group => group.WorkspaceId == workspaceId)
                    .Select(group => group.GroupId)
                    .Distinct()
                    .ToList());
        }

        throw new UnauthorizedAccessException();
    }

    // The scope, after checking that the quiz (when it exists in the
    // workspace) is one the user may work on. A missing quiz is left to
    // the caller, which answers "not found".
    public static async Task<StaffScope> ForQuizAsync(
        ApplicationDbContext context,
        ClaimsPrincipal user,
        int? quizId)
    {
        var scope = await ResolveAsync(context, user);

        if (quizId is { } id && !scope.IsOwner)
        {
            var quiz = await context.Quizzes
                .Where(item => item.Id == id && item.WorkspaceId == scope.WorkspaceId)
                .Select(item => new { item.GroupId })
                .FirstOrDefaultAsync();

            if (quiz is not null && !scope.Covers(quiz.GroupId))
            {
                throw new UnauthorizedAccessException();
            }
        }

        return scope;
    }

    // The same check for a lesson (its materials and question bank).
    public static async Task<StaffScope> ForLessonAsync(
        ApplicationDbContext context,
        ClaimsPrincipal user,
        int? lessonId)
    {
        var scope = await ResolveAsync(context, user);

        if (lessonId is { } id && !scope.IsOwner)
        {
            var lesson = await context.Lessons
                .Where(item => item.Id == id && item.WorkspaceId == scope.WorkspaceId)
                .Select(item => new { item.GroupId })
                .FirstOrDefaultAsync();

            if (lesson is not null && !scope.Covers(lesson.GroupId))
            {
                throw new UnauthorizedAccessException();
            }
        }

        return scope;
    }

    // The same check for an assignment (homework).
    public static async Task<StaffScope> ForAssignmentAsync(
        ApplicationDbContext context,
        ClaimsPrincipal user,
        int? assignmentId)
    {
        var scope = await ResolveAsync(context, user);

        if (assignmentId is { } id && !scope.IsOwner)
        {
            var assignment = await context.Assignments
                .Where(item => item.Id == id && item.WorkspaceId == scope.WorkspaceId)
                .Select(item => new { item.GroupId })
                .FirstOrDefaultAsync();

            if (assignment is not null && !scope.Covers(assignment.GroupId))
            {
                throw new UnauthorizedAccessException();
            }
        }

        return scope;
    }
}
