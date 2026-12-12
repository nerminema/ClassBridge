using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

public class MessagingLimitService
{
    private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;

    public MessagingLimitService(IDbContextFactory<ApplicationDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    public async Task<MessagingLimitSettings> GetSettingsAsync(
        ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);
        var (_, workspaceId) = await GetTeacherAsync(context, user);

        var defaultLimit = await GetDefaultAsync(context, workspaceId, cancellationToken);

        var recipients = await ConversationService.LoadRecipientsAsync(
            context, workspaceId, cancellationToken);

        var exceptions = await context.MessagingLimits
            .AsNoTracking()
            .Where(l => l.WorkspaceId == workspaceId && l.UserId != null)
            .ToDictionaryAsync(l => l.UserId!, l => l.DailyLimit, cancellationToken);

        var start = StartOfTodayUtc();

        var sent = await context.ConversationMessages
            .AsNoTracking()
            .Where(m => m.Conversation.WorkspaceId == workspaceId &&
                        m.SentAtUtc >= start)
            .GroupBy(m => m.SenderUserId)
            .Select(g => new { UserId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.UserId, x => x.Count, cancellationToken);

        return new MessagingLimitSettings
        {
            DefaultLimit = defaultLimit,
            Users = recipients.Select(r => new MessagingLimitUserRow
            {
                UserId = r.UserId,
                Name = r.Name,
                Role = r.Role,
                Detail = r.Detail,
                DailyLimit = exceptions.TryGetValue(r.UserId, out var own)
                    ? own
                    : defaultLimit,
                HasException = exceptions.ContainsKey(r.UserId),
                SentToday = sent.GetValueOrDefault(r.UserId)
            }).ToList()
        };
    }

    public async Task SetDefaultAsync(
        ClaimsPrincipal user,
        int dailyLimit,
        CancellationToken cancellationToken = default)
    {
        if (dailyLimit < 1 || dailyLimit > MessagingLimitDefaults.MaxDailyLimit)
        {
            throw new ValidationException("The default limit must be between 1 and 500.");
        }

        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);
        var (userId, workspaceId) = await GetTeacherAsync(context, user);

        var row = await context.MessagingLimits.FirstOrDefaultAsync(
            l => l.WorkspaceId == workspaceId && l.UserId == null,
            cancellationToken);

        if (row is null)
        {
            row = new MessagingLimit { WorkspaceId = workspaceId };
            context.MessagingLimits.Add(row);
        }

        row.DailyLimit = dailyLimit;
        row.UpdatedByUserId = userId;
        row.UpdatedAtUtc = DateTime.UtcNow;

        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task SetUserLimitAsync(
        ClaimsPrincipal user,
        string targetUserId,
        int dailyLimit,
        CancellationToken cancellationToken = default)
    {
        if (dailyLimit < 0 || dailyLimit > MessagingLimitDefaults.MaxDailyLimit)
        {
            throw new ValidationException("The limit must be between 0 and 500.");
        }

        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);
        var (userId, workspaceId) = await GetTeacherAsync(context, user);

        var recipients = await ConversationService.LoadRecipientsAsync(
            context, workspaceId, cancellationToken);

        if (!recipients.Any(r => r.UserId == targetUserId))
        {
            throw new KeyNotFoundException();
        }

        var row = await context.MessagingLimits.FirstOrDefaultAsync(
            l => l.WorkspaceId == workspaceId && l.UserId == targetUserId,
            cancellationToken);

        if (row is null)
        {
            row = new MessagingLimit
            {
                WorkspaceId = workspaceId,
                UserId = targetUserId
            };
            context.MessagingLimits.Add(row);
        }

        row.DailyLimit = dailyLimit;
        row.UpdatedByUserId = userId;
        row.UpdatedAtUtc = DateTime.UtcNow;

        await context.SaveChangesAsync(cancellationToken);
    }

    // Removes the exception so the user follows the default limit again.
    public async Task RemoveUserLimitAsync(
        ClaimsPrincipal user,
        string targetUserId,
        CancellationToken cancellationToken = default)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);
        var (_, workspaceId) = await GetTeacherAsync(context, user);

        var row = await context.MessagingLimits.FirstOrDefaultAsync(
            l => l.WorkspaceId == workspaceId && l.UserId == targetUserId,
            cancellationToken);

        if (row is null)
        {
            return;
        }

        context.MessagingLimits.Remove(row);
        await context.SaveChangesAsync(cancellationToken);
    }

    // Called by ConversationService before a student or parent sends a message.
    internal static async Task EnsureCanSendAsync(
        ApplicationDbContext context,
        int workspaceId,
        string userId,
        CancellationToken cancellationToken)
    {
        var rows = await context.MessagingLimits
            .AsNoTracking()
            .Where(l => l.WorkspaceId == workspaceId &&
                        (l.UserId == userId || l.UserId == null))
            .ToListAsync(cancellationToken);

        var limit =
            rows.FirstOrDefault(l => l.UserId == userId)?.DailyLimit ??
            rows.FirstOrDefault(l => l.UserId == null)?.DailyLimit ??
            MessagingLimitDefaults.DailyLimit;

        if (limit <= 0)
        {
            throw new ValidationException(
                "Messaging is turned off for your account. Please contact your teacher.");
        }

        var start = StartOfTodayUtc();

        var sent = await context.ConversationMessages
            .CountAsync(
                m => m.SenderUserId == userId &&
                     m.Conversation.WorkspaceId == workspaceId &&
                     m.SentAtUtc >= start,
                cancellationToken);

        if (sent >= limit)
        {
            throw new ValidationException(
                $"You have reached the daily limit of {limit} messages. You can send messages again tomorrow.");
        }
    }

    private static async Task<int> GetDefaultAsync(
        ApplicationDbContext context,
        int workspaceId,
        CancellationToken cancellationToken)
    {
        var row = await context.MessagingLimits
            .AsNoTracking()
            .FirstOrDefaultAsync(
                l => l.WorkspaceId == workspaceId && l.UserId == null,
                cancellationToken);

        return row?.DailyLimit ?? MessagingLimitDefaults.DailyLimit;
    }

    // The day resets at midnight in Cairo.
    private static DateTime StartOfTodayUtc()
    {
        foreach (var id in new[] { "Egypt Standard Time", "Africa/Cairo" })
        {
            try
            {
                var zone = TimeZoneInfo.FindSystemTimeZoneById(id);
                var localNow = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone);

                return TimeZoneInfo.ConvertTimeToUtc(
                    DateTime.SpecifyKind(localNow.Date, DateTimeKind.Unspecified), zone);
            }
            catch (TimeZoneNotFoundException)
            {
            }
        }

        return DateTime.UtcNow.Date;
    }

    private static async Task<(string UserId, int WorkspaceId)> GetTeacherAsync(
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

        return (userId, workspaceId ?? throw new UnauthorizedAccessException(
            "No accessible workspace was found."));
    }
}