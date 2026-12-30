using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Configuration;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClassBridge.Services;

public sealed class NotificationService
{
    private const int PageSize = 20;

    private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;
    private readonly NotificationEmailSender _emailSender;
    private readonly EmailSettings _emailSettings;

    public NotificationService(
        IDbContextFactory<ApplicationDbContext> contextFactory,
        NotificationEmailSender emailSender,
        IOptions<EmailSettings> emailSettings)
    {
        _contextFactory = contextFactory;
        _emailSender = emailSender;
        _emailSettings = emailSettings.Value;
    }

    // Unread and asking for something. Decided from the type and the English
    // title each sender writes, so it also works for older notifications: a new
    // or renamed title that asks for something has to be listed here.
    private static readonly Expression<Func<Notification, bool>> NeedsAction = item =>
        !item.IsRead &&
        (item.Type == NotificationType.Message ||
         item.Type == NotificationType.Complaint ||
         (item.Type == NotificationType.Homework &&
             (item.Title.StartsWith("New homework:") || item.Title.StartsWith("Homework due soon:"))) ||
         (item.Type == NotificationType.Quiz &&
             (item.Title.StartsWith("New quiz:") || item.Title.StartsWith("Quiz starting soon:"))) ||
         (item.Type == NotificationType.Payment &&
             (item.Title.Contains("payment required") || item.Title.Contains("payment due") ||
              item.Title.Contains("have not paid") || item.Title == "Payment failed" ||
              item.Title == "Price change request")) ||
         // Sent as System so that they cannot be switched off.
         (item.Type == NotificationType.System &&
             (item.Title == "Link request" || item.Title.Contains("payment due") ||
              item.Title.Contains("renews soon"))) ||
         (item.Type == NotificationType.Report && item.LinkUrl == "/reports/monthly") ||
         (item.Type == NotificationType.StudentAlert &&
             !item.Title.Contains(" was removed from ") && !item.Title.Contains(" was banned from ")));

    private static readonly Expression<Func<Notification, bool>> Updates =
        Expression.Lambda<Func<Notification, bool>>(Expression.Not(NeedsAction.Body), NeedsAction.Parameters);

    // Every signed-in user sees only their own notifications.
    public async Task<NotificationListResponse> GetNotificationsAsync(
        ClaimsPrincipal user,
        NotificationFilter filter,
        int page = 1)
    {
        if (page < 1 || page > int.MaxValue / PageSize)
        {
            throw new ValidationException("Invalid page number.");
        }

        var userId = GetUserId(user);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var own = context.Notifications
            .AsNoTracking()
            .Where(item => item.RecipientUserId == userId);

        var unreadCount = await own.CountAsync(item => !item.IsRead);

        var actionCount = await own.CountAsync(NeedsAction);

        var query = filter switch
        {
            NotificationFilter.Unread => own.Where(item => !item.IsRead),
            NotificationFilter.NeedsAction => own.Where(NeedsAction),
            NotificationFilter.Updates => own.Where(Updates),
            _ => own
        };

        var totalCount = await query.CountAsync();

        var items = await query
            .OrderByDescending(item => item.CreatedAtUtc)
            .ThenByDescending(item => item.Id)
            .Skip((page - 1) * PageSize)
            .Take(PageSize)
            .Select(item => new NotificationItem
            {
                Id = item.Id,
                Type = item.Type,
                Title = item.Title,
                Message = item.Message,
                LinkUrl = item.LinkUrl,
                IsRead = item.IsRead,
                CreatedAtUtc = item.CreatedAtUtc,
                ReadAtUtc = item.ReadAtUtc
            })
            .ToListAsync();

        return new NotificationListResponse
        {
            Items = items,
            TotalCount = totalCount,
            UnreadCount = unreadCount,
            ActionCount = actionCount,
            Page = page,
            PageSize = PageSize
        };
    }

    public async Task<int> GetUnreadCountAsync(ClaimsPrincipal user)
    {
        var userId = GetUserId(user);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        return await context.Notifications
            .CountAsync(item =>
                item.RecipientUserId == userId &&
                !item.IsRead);
    }

    // Returns false when the notification is not found for this user.
    // Marking an already-read notification is not an error.
    public async Task<bool> MarkAsReadAsync(ClaimsPrincipal user, int id)
    {
        var userId = GetUserId(user);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var notification = await context.Notifications
            .FirstOrDefaultAsync(item =>
                item.Id == id &&
                item.RecipientUserId == userId);

        if (notification is null)
        {
            return false;
        }

        if (!notification.IsRead)
        {
            notification.IsRead = true;
            notification.ReadAtUtc = DateTime.UtcNow;

            await context.SaveChangesAsync();
        }

        return true;
    }

    // Returns false when the notification is not found for this user. Email
    // delivery records stay (for the teacher's delivery history); they only
    // lose the link to the notification that is gone.
    public async Task<bool> DeleteAsync(ClaimsPrincipal user, int id)
    {
        var userId = GetUserId(user);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var owned = await context.Notifications
            .AnyAsync(item => item.Id == id && item.RecipientUserId == userId);

        if (!owned)
        {
            return false;
        }

        await using var transaction = context.Database.IsRelational()
            ? await context.Database.BeginTransactionAsync()
            : null;

        await context.NotificationDeliveries
            .Where(delivery => delivery.NotificationId == id)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(delivery => delivery.NotificationId, (int?)null));

        await context.Notifications
            .Where(item => item.Id == id && item.RecipientUserId == userId)
            .ExecuteDeleteAsync();

        if (transaction is not null)
        {
            await transaction.CommitAsync();
        }

        return true;
    }

    // Returns how many notifications were marked as read.
    public async Task<int> MarkAllAsReadAsync(ClaimsPrincipal user)
    {
        var userId = GetUserId(user);
        var now = DateTime.UtcNow;

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        return await context.Notifications
            .Where(item =>
                item.RecipientUserId == userId &&
                !item.IsRead)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.IsRead, true)
                .SetProperty(item => item.ReadAtUtc, (DateTime?)now));
    }

    // For other features (announcements, attendance, ...) to call from
    // the server. It is not exposed through the API.
    //
    // It follows the recipient's preferences, creates the in-app
    // notification and/or sends the email, and records every delivery
    // for the delivery history. Email problems are recorded, not thrown.
    public async Task CreateAsync(
        int? workspaceId,
        string recipientUserId,
        NotificationType type,
        string title,
        string message,
        string? linkUrl = null)
    {
        title = (title ?? string.Empty).Trim();
        message = (message ?? string.Empty).Trim();
        linkUrl = string.IsNullOrWhiteSpace(linkUrl)
            ? null
            : linkUrl.Trim();

        if (string.IsNullOrWhiteSpace(recipientUserId))
        {
            throw new ValidationException("A recipient is required.");
        }

        if (title.Length is < 2 or > 150)
        {
            throw new ValidationException(
                "Title must be between 2 and 150 characters.");
        }

        if (message.Length is < 2 or > 1000)
        {
            throw new ValidationException(
                "Message must be between 2 and 1000 characters.");
        }

        if (linkUrl is not null && !IsInternalLink(linkUrl))
        {
            throw new ValidationException(
                "The link must be a page inside the application.");
        }

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var recipient = await context.Users
            .AsNoTracking()
            .Where(item => item.Id == recipientUserId)
            .Select(item => new { item.Email })
            .FirstOrDefaultAsync();

        if (recipient is null)
        {
            throw new ValidationException("The recipient was not found.");
        }

        var preference = await context.NotificationPreferences
            .AsNoTracking()
            .FirstOrDefaultAsync(item =>
                item.UserId == recipientUserId &&
                item.Type == type);

        // System notifications are always delivered in the app.
        var inApp = type == NotificationType.System ||
                    (preference?.InAppEnabled ?? true);

        var email = preference?.EmailEnabled ?? true;

        if (inApp)
        {
            var notification = new Notification
            {
                WorkspaceId = workspaceId,
                RecipientUserId = recipientUserId,
                Type = type,
                Title = title,
                Message = message,
                LinkUrl = linkUrl
            };

            context.Notifications.Add(notification);
            await context.SaveChangesAsync();

            var now = DateTime.UtcNow;

            context.NotificationDeliveries.Add(new NotificationDelivery
            {
                WorkspaceId = workspaceId,
                NotificationId = notification.Id,
                RecipientUserId = recipientUserId,
                RecipientEmail = recipient.Email,
                Type = type,
                Channel = DeliveryChannel.InApp,
                Status = DeliveryStatus.Sent,
                Title = title,
                Message = message,
                Attempts = 1,
                LastAttemptAtUtc = now,
                SentAtUtc = now
            });

            await context.SaveChangesAsync();
        }

        // When email sending is turned off, there is no attempt to record.
        if (email && _emailSettings.Enabled)
        {
            var delivery = new NotificationDelivery
            {
                WorkspaceId = workspaceId,
                RecipientUserId = recipientUserId,
                RecipientEmail = recipient.Email,
                Type = type,
                Channel = DeliveryChannel.Email,
                Status = DeliveryStatus.Pending,
                Title = title,
                Message = message
            };

            context.NotificationDeliveries.Add(delivery);
            await context.SaveChangesAsync();

            await _emailSender.AttemptAsync(context, delivery);
        }
    }

    // Only "/something" is allowed. "//host", "/\host" and anything with
    // a scheme could send the user to another website.
    private static bool IsInternalLink(string link)
    {
        return link.Length <= 300 &&
               link[0] == '/' &&
               !link.StartsWith("//", StringComparison.Ordinal) &&
               !link.Contains('\\') &&
               !link.Contains(':') &&
               !link.Any(char.IsControl);
    }

    private static string GetUserId(ClaimsPrincipal user)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);

        if (user.Identity?.IsAuthenticated != true ||
            string.IsNullOrWhiteSpace(userId))
        {
            throw new UnauthorizedAccessException();
        }

        return userId;
    }
}