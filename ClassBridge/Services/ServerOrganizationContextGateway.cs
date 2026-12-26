using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using ClassBridge.Data;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// Tells the menu and the pages how the signed-in account belongs to an
// organization. It grants nothing: each service checks again.
public sealed class ServerOrganizationContextGateway(
    IDbContextFactory<ApplicationDbContext> contextFactory,
    AuthenticationStateProvider authentication) : IOrganizationContextGateway
{
    public async Task<OrganizationContext> GetMineAsync()
    {
        var user = (await authentication.GetAuthenticationStateAsync()).User;
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);

        if (user.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(userId))
        {
            return OrganizationContext.None;
        }

        await using var context = await contextFactory.CreateDbContextAsync();
        return await ReadAsync(context, userId);
    }

    // Also used by the server pages that draw the app's header.
    public static async Task<OrganizationContext> ReadAsync(ApplicationDbContext context, string userId)
    {
        var row = await context.OrganizationMembers
            .AsNoTracking()
            .Where(member => member.UserId == userId && member.IsActive)
            .Select(member => new
            {
                member.Kind,
                member.Organization.Name,
                member.CanManagePeople,
                member.CanManageGroups,
                member.CanManageMoney,
                member.CanSendAnnouncements,
                member.MaySeeEarnings
            })
            .FirstOrDefaultAsync();

        // "Organization notices" appears once there is something to read.
        if (row is null)
        {
            return await OrganizationAnnouncementService.FamilyReadQuery(context, userId).AnyAsync()
                ? OrganizationContext.None with { HasNotices = true }
                : OrganizationContext.None;
        }

        var owner = row.Kind == OrganizationMemberKind.Owner;

        // Whoever can publish has the announcements screen instead.
        var hasNotices = !owner && !row.CanSendAnnouncements &&
                         await (await OrganizationAnnouncementService.CanReadQueryAsync(context, userId)).AnyAsync();

        return new OrganizationContext(
            row.Name,
            row.Kind,
            owner || row.CanManagePeople,
            owner || row.CanManageGroups,
            owner || row.CanManageMoney,
            owner || row.CanSendAnnouncements,
            row.MaySeeEarnings,
            hasNotices);
    }
}
