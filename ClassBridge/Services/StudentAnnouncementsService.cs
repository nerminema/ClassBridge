using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// Published announcements for the groups a student is an active member of,
// plus the ones teachers sent to all their groups.
public sealed class StudentAnnouncementsService(
    IDbContextFactory<ApplicationDbContext> contextFactory,
    AuthenticationStateProvider authentication) : IStudentAnnouncementsGateway
{
    public async Task<List<StudentAnnouncementItem>> GetLatestAsync(int take = 10)
    {
        var user = (await authentication.GetAuthenticationStateAsync()).User;
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (user.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(userId) || !user.IsInRole(AppRoles.Student))
            return [];

        take = Math.Clamp(take, 1, 30);
        await using var db = await contextFactory.CreateDbContextAsync();

        var mine = await db.GroupMembers.AsNoTracking()
            .Where(m => m.UserId == userId && m.Role == GroupRole.Student &&
                        m.Status == GroupMemberStatus.Active && !m.Group.IsArchived)
            .Select(m => new
            {
                m.GroupId, m.Group.WorkspaceId, m.Group.Name,
                m.Group.OwnerUserId, m.Group.Workspace.OrganizationId
            })
            .ToListAsync();
        if (mine.Count == 0) return [];

        var groupIds = mine.Select(g => g.GroupId).ToList();
        var workspaceIds = mine.Select(g => g.WorkspaceId).Distinct().ToList();

        var rows = await db.Announcements.AsNoTracking()
            .Where(a => a.IsPublished && !a.IsArchived && a.PublishedAtUtc != null &&
                        ((a.GroupId != null && groupIds.Contains(a.GroupId.Value)) ||
                         (a.GroupId == null && workspaceIds.Contains(a.WorkspaceId))))
            .OrderByDescending(a => a.PublishedAtUtc)
            .Take(take)
            .Select(a => new { a.Id, a.Title, a.Body, a.GroupId, a.WorkspaceId, a.CreatedByUserId, a.PublishedAtUtc })
            .ToListAsync();

        var authorIds = rows.Select(r => r.CreatedByUserId).Where(id => id != null).Distinct().ToList();
        var authors = await db.Users.AsNoTracking().Where(u => authorIds.Contains(u.Id))
            .Select(u => new { u.Id, u.FullName, u.UserName }).ToListAsync();

        string Author(string? id)
        {
            var found = authors.FirstOrDefault(a => a.Id == id);
            return string.IsNullOrWhiteSpace(found?.FullName) ? found?.UserName ?? "Teacher" : found.FullName.Trim();
        }

        var items = rows.Select(r => new StudentAnnouncementItem
        {
            Id = r.Id,
            Key = $"a-{r.Id}",
            Title = r.Title,
            Body = r.Body,
            AuthorName = Author(r.CreatedByUserId),
            GroupName = r.GroupId is { } gid
                ? mine.First(g => g.GroupId == gid).Name
                : string.Join(", ", mine.Where(g => g.WorkspaceId == r.WorkspaceId).Select(g => g.Name)),
            PublishedAtUtc = DateTime.SpecifyKind(r.PublishedAtUtc!.Value, DateTimeKind.Utc)
        }).ToList();

        // Students of an organization's teachers also get its announcements.
        if (mine.All(g => g.OrganizationId == null)) return items;

        var readable = await OrganizationAnnouncementService.CanReadQueryAsync(db, userId);
        var notices = await readable
            .OrderByDescending(a => a.PublishedAtUtc)
            .Take(take)
            .Select(a => new
            {
                a.Id, a.Title, a.Body, a.OrganizationId, a.TargetGroupId, a.TargetTeacherUserId,
                a.PublishedAtUtc, Organization = a.Organization.Name
            })
            .ToListAsync();

        items.AddRange(notices.Select(n => new StudentAnnouncementItem
        {
            Id = n.Id,
            Key = $"o-{n.Id}",
            Title = n.Title,
            Body = n.Body,
            AuthorName = n.Organization,
            FromOrganization = true,
            GroupName = string.Join(", ", mine
                .Where(g => g.OrganizationId == n.OrganizationId &&
                            (n.TargetGroupId == null || g.GroupId == n.TargetGroupId) &&
                            (n.TargetTeacherUserId == null || g.OwnerUserId == n.TargetTeacherUserId))
                .Select(g => g.Name)),
            PublishedAtUtc = DateTime.SpecifyKind(n.PublishedAtUtc, DateTimeKind.Utc)
        }));

        return items.OrderByDescending(item => item.PublishedAtUtc).Take(take).ToList();
    }
}
