using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// Who is this student, and may they see work that belongs to a group?
// One place, so lessons, materials, homework and quizzes all agree.
public sealed record StudentAccessInfo(string UserId, int StudentId);

public static class StudentAccess
{
    public static string GetUserId(ClaimsPrincipal user)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);

        if (user.Identity?.IsAuthenticated != true ||
            string.IsNullOrWhiteSpace(userId) ||
            !user.IsInRole(AppRoles.Student))
        {
            throw new UnauthorizedAccessException();
        }

        return userId;
    }

    // Null when this student may not see the work: they have no profile in
    // the workspace, or work in a group they are not paid up in.
    public static async Task<StudentAccessInfo?> ResolveAsync(
        ApplicationDbContext context,
        ClaimsPrincipal user,
        int workspaceId,
        int? groupId)
    {
        var userId = GetUserId(user);

        var studentId = await context.Students
            .Where(student =>
                student.WorkspaceId == workspaceId &&
                student.UserId == userId &&
                !student.IsArchived)
            .Select(student => (int?)student.Id)
            .FirstOrDefaultAsync();

        if (studentId is null)
        {
            return null;
        }

        if (groupId is { } id)
        {
            var now = DateTime.UtcNow;

            // PaidUntilUtc is null or in the past for a lapsed student,
            // so the comparison is false for them.
            var inGroup = await context.GroupMembers.AnyAsync(member =>
                member.GroupId == id &&
                member.UserId == userId &&
                member.Role == GroupRole.Student &&
                member.Status == GroupMemberStatus.Active &&
                member.PaidUntilUtc > now &&
                !member.Group.IsArchived &&
                member.Group.SuspendedAtUtc == null);

            if (!inGroup)
            {
                return null;
            }
        }

        return new StudentAccessInfo(userId, studentId.Value);
    }
}
