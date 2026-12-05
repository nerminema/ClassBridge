using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Configuration;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClassBridge.Services;

public sealed class NotificationDeliveryService
{
    private const int PageSize = 20;

    private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;
    private readonly NotificationEmailSender _emailSender;
    private readonly EmailSettings _emailSettings;

    public NotificationDeliveryService(
        IDbContextFactory<ApplicationDbContext> contextFactory,
        NotificationEmailSender emailSender,
        IOptions<EmailSettings> emailSettings)
    {
        _contextFactory = contextFactory;
        _emailSender = emailSender;
        _emailSettings = emailSettings.Value;
    }

    public async Task<NotificationDeliveryListResponse> GetDeliveriesAsync(
        ClaimsPrincipal user,
        DeliveryStatus? status,
        int page = 1)
    {
        if (page < 1 || page > int.MaxValue / PageSize)
        {
            throw new ValidationException("Invalid page number.");
        }

        if (status is { } value && !Enum.IsDefined(value))
        {
            throw new ValidationException("Unknown delivery status.");
        }

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        var all = context.NotificationDeliveries
            .AsNoTracking()
            .Where(item => item.WorkspaceId == workspaceId);

        var failedCount = await all.CountAsync(
            item => item.Status == DeliveryStatus.Failed);

        var query = status is { } filter
            ? all.Where(item => item.Status == filter)
            : all;

        var totalCount = await query.CountAsync();

        var items = await Project(
                query
                    .OrderByDescending(item => item.CreatedAtUtc)
                    .ThenByDescending(item => item.Id)
                    .Skip((page - 1) * PageSize)
                    .Take(PageSize))
            .ToListAsync();

        return new NotificationDeliveryListResponse
        {
            Items = items,
            TotalCount = totalCount,
            FailedCount = failedCount,
            Page = page,
            PageSize = PageSize
        };
    }

    // Returns null when the delivery is not found in the workspace.
    public async Task<NotificationDeliveryItem?> RetryAsync(
        ClaimsPrincipal user,
        int id)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        var delivery = await context.NotificationDeliveries
            .FirstOrDefaultAsync(item =>
                item.Id == id &&
                item.WorkspaceId == workspaceId);

        if (delivery is null)
        {
            return null;
        }

        if (delivery.Channel != DeliveryChannel.Email ||
            delivery.Status != DeliveryStatus.Failed)
        {
            throw new ValidationException(
                "Only failed emails can be sent again.");
        }

        if (delivery.Attempts >= NotificationEmailSender.MaxAttempts)
        {
            throw new ValidationException(
                "This email already used all its attempts.");
        }

        if (!_emailSettings.Enabled)
        {
            throw new ValidationException(
                "Email sending is turned off.");
        }

        await _emailSender.AttemptAsync(context, delivery);

        return await Project(
                context.NotificationDeliveries
                    .AsNoTracking()
                    .Where(item => item.Id == id))
            .FirstOrDefaultAsync();
    }

    private static IQueryable<NotificationDeliveryItem> Project(
        IQueryable<NotificationDelivery> query)
    {
        return query.Select(item => new NotificationDeliveryItem
        {
            Id = item.Id,
            Type = item.Type,
            Channel = item.Channel,
            Status = item.Status,
            RecipientEmail = item.RecipientEmail,
            Title = item.Title,
            Attempts = item.Attempts,
            LastError = item.LastError,
            CreatedAtUtc = item.CreatedAtUtc,
            LastAttemptAtUtc = item.LastAttemptAtUtc,
            SentAtUtc = item.SentAtUtc,
            CanRetry = item.Channel == DeliveryChannel.Email &&
                       item.Status == DeliveryStatus.Failed &&
                       item.Attempts < NotificationEmailSender.MaxAttempts
        });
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