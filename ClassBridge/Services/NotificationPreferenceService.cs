using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

public sealed class NotificationPreferenceService
{
    private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;

    public NotificationPreferenceService(
        IDbContextFactory<ApplicationDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    // Always returns one item per notification type. A type without a
    // saved row uses the default: everything enabled.
    public async Task<List<NotificationPreferenceItem>> GetPreferencesAsync(
        ClaimsPrincipal user)
    {
        var userId = GetUserId(user);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var saved = await context.NotificationPreferences
            .AsNoTracking()
            .Where(item => item.UserId == userId)
            .ToListAsync();

        return BuildResult(saved);
    }

    public async Task<List<NotificationPreferenceItem>> SavePreferencesAsync(
        ClaimsPrincipal user,
        SaveNotificationPreferencesRequest request)
    {
        var userId = GetUserId(user);

        Validator.ValidateObject(
            request,
            new ValidationContext(request),
            validateAllProperties: true);

        var types = request.Items.Select(item => item.Type).ToList();

        if (types.Any(type => !Enum.IsDefined(type)))
        {
            throw new ValidationException("Unknown notification type.");
        }

        if (types.Distinct().Count() != types.Count)
        {
            throw new ValidationException(
                "Each notification type can appear only once.");
        }

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var existing = await context.NotificationPreferences
            .Where(item => item.UserId == userId)
            .ToListAsync();

        var now = DateTime.UtcNow;

        foreach (var item in request.Items)
        {
            // System notifications can never be turned off in the app.
            var inApp = item.Type == NotificationType.System
                || item.InAppEnabled;

            var row = existing.FirstOrDefault(
                preference => preference.Type == item.Type);

            if (row is null)
            {
                context.NotificationPreferences.Add(
                    new NotificationPreference
                    {
                        UserId = userId,
                        Type = item.Type,
                        InAppEnabled = inApp,
                        EmailEnabled = item.EmailEnabled,
                        UpdatedAtUtc = now
                    });
            }
            else
            {
                row.InAppEnabled = inApp;
                row.EmailEnabled = item.EmailEnabled;
                row.UpdatedAtUtc = now;
            }
        }

        await context.SaveChangesAsync();

        var saved = await context.NotificationPreferences
            .AsNoTracking()
            .Where(item => item.UserId == userId)
            .ToListAsync();

        return BuildResult(saved);
    }

    private static List<NotificationPreferenceItem> BuildResult(
        List<NotificationPreference> saved)
    {
        return Enum.GetValues<NotificationType>()
            .Select(type =>
            {
                var row = saved.FirstOrDefault(item => item.Type == type);

                return new NotificationPreferenceItem
                {
                    Type = type,
                    InAppEnabled = row?.InAppEnabled ?? true,
                    EmailEnabled = row?.EmailEnabled ?? true
                };
            })
            .ToList();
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