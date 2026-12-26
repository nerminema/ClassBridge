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

        await using var db = await contextFactory.CreateDbContextAsync();

        var group = await db.Groups
            .AsNoTracking()
            .Where(g => g.Id == groupId)
            .Select(g => new { g.WorkspaceId, g.OwnerUserId })
            .FirstOrDefaultAsync();

        if (group is null || await OrganizationAccess.IsClosedAsync(db, group.WorkspaceId))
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

        var marks = await GroupMarks.LoadAsync(db, [(groupId, group.WorkspaceId)], DateTime.UtcNow);
        return marks[groupId].Summary();
    }
}
