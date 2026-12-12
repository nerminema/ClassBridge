using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ClassBridge.Services;

public sealed class AnnouncementService
{
    private const int PageSize = 20;

    private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;
    private readonly NotificationService _notifications;
    private readonly ILogger<AnnouncementService> _logger;

    public AnnouncementService(
        IDbContextFactory<ApplicationDbContext> contextFactory,
        NotificationService notifications,
        ILogger<AnnouncementService> logger)
    {
        _contextFactory = contextFactory;
        _notifications = notifications;
        _logger = logger;
    }

    // When a group is given, the list shows that group's announcements
    // and the ones sent to all groups.
    public async Task<AnnouncementListResponse> GetAnnouncementsAsync(
        ClaimsPrincipal user,
        string? search,
        int? groupId,
        AnnouncementStatusFilter status,
        int page = 1)
    {
        if (page < 1 || page > int.MaxValue / PageSize)
        {
            throw new ValidationException("Invalid page number.");
        }

        search = search?.Trim();

        if (search?.Length > 100)
        {
            throw new ValidationException(
                "Search text cannot exceed 100 characters.");
        }

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        var query = context.Announcements
            .AsNoTracking()
            .Where(item =>
                item.WorkspaceId == workspaceId &&
                !item.IsArchived);

        if (groupId is > 0)
        {
            var id = groupId.Value;

            query = query.Where(item =>
                item.GroupId == id ||
                item.GroupId == null);
        }

        if (status == AnnouncementStatusFilter.Published)
        {
            query = query.Where(item => item.IsPublished);
        }
        else if (status == AnnouncementStatusFilter.Draft)
        {
            query = query.Where(item => !item.IsPublished);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(item => item.Title.Contains(search));
        }

        var totalCount = await query.CountAsync();

        var items = await Project(
                query
                    .OrderByDescending(item => item.CreatedAtUtc)
                    .ThenByDescending(item => item.Id)
                    .Skip((page - 1) * PageSize)
                    .Take(PageSize))
            .ToListAsync();

        return new AnnouncementListResponse
        {
            Items = items,
            TotalCount = totalCount,
            Page = page,
            PageSize = PageSize
        };
    }

    public async Task<AnnouncementItem?> GetAnnouncementAsync(
        ClaimsPrincipal user,
        int id)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        return await FindItemAsync(context, workspaceId, id);
    }

    // New announcements always start as drafts.
    public async Task<AnnouncementItem> CreateAnnouncementAsync(
        ClaimsPrincipal user,
        SaveAnnouncementRequest request)
    {
        var input = Normalize(request);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        await GroupAccess.EnsureGroupAsync(context, workspaceId, input.GroupId);

        var announcement = new Announcement
        {
            WorkspaceId = workspaceId,
            GroupId = input.GroupId,
            Title = input.Title,
            Body = input.Body,
            IsPublished = false,
            CreatedByUserId = user.FindFirstValue(
                ClaimTypes.NameIdentifier)
        };

        context.Announcements.Add(announcement);
        await context.SaveChangesAsync();

        return await FindItemAsync(context, workspaceId, announcement.Id)
            ?? throw new InvalidOperationException(
                "The announcement could not be loaded after saving.");
    }

    // Returns null when the announcement is not found in the workspace.
    public async Task<AnnouncementItem?> UpdateAnnouncementAsync(
        ClaimsPrincipal user,
        int id,
        SaveAnnouncementRequest request)
    {
        var input = Normalize(request);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        var announcement = await FindEntityAsync(context, workspaceId, id);

        if (announcement is null)
        {
            return null;
        }

        // An unchanged group may stay even if it was archived since.
        if (announcement.GroupId != input.GroupId)
        {
            await GroupAccess.EnsureGroupAsync(
                context,
                workspaceId,
                input.GroupId);
        }

        announcement.GroupId = input.GroupId;
        announcement.Title = input.Title;
        announcement.Body = input.Body;
        announcement.UpdatedAtUtc = DateTime.UtcNow;

        await context.SaveChangesAsync();

        return await FindItemAsync(context, workspaceId, announcement.Id);
    }

    // Returns null when the announcement is not found in the workspace.
    public async Task<AnnouncementItem?> SetPublishedAsync(
        ClaimsPrincipal user,
        int id,
        bool isPublished)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        var announcement = await FindEntityAsync(context, workspaceId, id);

        if (announcement is null)
        {
            return null;
        }

        if (announcement.IsPublished != isPublished)
        {
            var now = DateTime.UtcNow;

            announcement.IsPublished = isPublished;
            announcement.PublishedAtUtc = isPublished ? now : null;
            announcement.UpdatedAtUtc = now;

            await context.SaveChangesAsync();

            if (isPublished)
            {
                await NotifyPublishedAsync(workspaceId, user, announcement);
            }
        }

        return await FindItemAsync(context, workspaceId, announcement.Id);
    }

    // Soft delete. Returns false when the announcement is not found.
    public async Task<bool> ArchiveAnnouncementAsync(
        ClaimsPrincipal user,
        int id)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        var announcement = await FindEntityAsync(context, workspaceId, id);

        if (announcement is null)
        {
            return false;
        }

        if (!announcement.IsArchived)
        {
            WorkspaceAudit.Add(context, workspaceId, user, "announcement.archive", "Announcement",
                id.ToString(System.Globalization.CultureInfo.InvariantCulture), announcement.Title);
        }

        announcement.IsArchived = true;
        announcement.UpdatedAtUtc = DateTime.UtcNow;

        await context.SaveChangesAsync();

        return true;
    }

    // The teacher who published it gets a confirmation. The group's
    // active members (or every group member in the workspace, for an
    // announcement sent to all groups) get the announcement itself.
    private async Task NotifyPublishedAsync(
        int workspaceId,
        ClaimsPrincipal user,
        Announcement announcement)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrWhiteSpace(userId))
        {
            return;
        }

        await TryNotifyAsync(
            workspaceId,
            userId,
            "Announcement published",
            $"\"{announcement.Title}\" was published.",
            "/announcements",
            announcement.Id);

        List<(string UserId, int GroupId)> recipients;

        try
        {
            await using var context =
                await _contextFactory.CreateDbContextAsync();

            var groupId = announcement.GroupId;

            var rows = await context.GroupMembers
                .AsNoTracking()
                .Where(member =>
                    member.Status == GroupMemberStatus.Active &&
                    member.UserId != userId &&
                    member.Group.WorkspaceId == workspaceId &&
                    !member.Group.IsArchived &&
                    (groupId == null || member.GroupId == groupId))
                .OrderBy(member => member.GroupId)
                .Select(member => new { member.UserId, member.GroupId })
                .ToListAsync();

            // One notification per person, linking to one of their groups.
            recipients = rows
                .GroupBy(row => row.UserId)
                .Select(row => (row.Key, row.First().GroupId))
                .ToList();
        }
        catch (Exception exception)
        {
            _logger.LogError(
                exception,
                "Could not load the recipients of announcement {AnnouncementId}.",
                announcement.Id);

            return;
        }

        var body = announcement.Body.Length > 1000
            ? announcement.Body[..997] + "..."
            : announcement.Body;

        foreach (var recipient in recipients)
        {
            await TryNotifyAsync(
                workspaceId,
                recipient.UserId,
                announcement.Title,
                body,
                $"/groups/{recipient.GroupId}/classroom",
                announcement.Id);
        }
    }

    // A notification problem must never block publishing, but it must
    // not disappear silently either.
    private async Task TryNotifyAsync(
        int workspaceId,
        string recipientUserId,
        string title,
        string message,
        string link,
        int announcementId)
    {
        try
        {
            await _notifications.CreateAsync(
                workspaceId,
                recipientUserId,
                NotificationType.Announcement,
                title,
                message,
                link);
        }
        catch (Exception exception)
        {
            _logger.LogError(
                exception,
                "Could not create the notification for announcement {AnnouncementId}.",
                announcementId);
        }
    }

    private static Task<Announcement?> FindEntityAsync(
        ApplicationDbContext context,
        int workspaceId,
        int id)
    {
        return context.Announcements
            .FirstOrDefaultAsync(item =>
                item.Id == id &&
                item.WorkspaceId == workspaceId &&
                !item.IsArchived);
    }

    private static Task<AnnouncementItem?> FindItemAsync(
        ApplicationDbContext context,
        int workspaceId,
        int id)
    {
        return Project(
                context.Announcements
                    .AsNoTracking()
                    .Where(item =>
                        item.Id == id &&
                        item.WorkspaceId == workspaceId &&
                        !item.IsArchived))
            .FirstOrDefaultAsync();
    }

    private static IQueryable<AnnouncementItem> Project(
        IQueryable<Announcement> query)
    {
        return query.Select(item => new AnnouncementItem
        {
            Id = item.Id,
            GroupId = item.GroupId,
            GroupName = item.Group != null ? item.Group.Name : null,
            Title = item.Title,
            Body = item.Body,
            IsPublished = item.IsPublished,
            PublishedAtUtc = item.PublishedAtUtc,
            CreatedAtUtc = item.CreatedAtUtc,
            UpdatedAtUtc = item.UpdatedAtUtc
        });
    }

    private static SaveAnnouncementRequest Normalize(
        SaveAnnouncementRequest request)
    {
        var input = new SaveAnnouncementRequest
        {
            GroupId = request.GroupId is > 0 ? request.GroupId : null,
            Title = (request.Title ?? string.Empty).Trim(),
            Body = (request.Body ?? string.Empty).Trim()
        };

        Validator.ValidateObject(
            input,
            new ValidationContext(input),
            validateAllProperties: true);

        return input;
    }

    // Same rule as the other services: only the teacher who owns the
    // workspace. Replace with a shared helper once Sherif defines
    // memberships for assistants.
    private static async Task<int> GetWorkspaceIdAsync(
        ApplicationDbContext context,
        ClaimsPrincipal user)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);

        if (user.Identity?.IsAuthenticated != true ||
            string.IsNullOrWhiteSpace(userId) ||
            !user.IsInRole(AppRoles.Teacher))
        {
            throw new UnauthorizedAccessException();
        }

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

        return workspaceId
            ?? throw new UnauthorizedAccessException(
                "No accessible workspace was found.");
    }
}