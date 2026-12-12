using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// Locking a student out needs no job: every request compares PaidUntilUtc
// with the clock. This worker only asks students to pay: one "renews soon"
// notice a few days before the cycle ends, and one "access locked" notice
// once it has ended. Each is sent once per paid period.
public sealed class SubscriptionReminderService(
    IServiceScopeFactory scopes,
    ILogger<SubscriptionReminderService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(10);

    // A run handles at most this many notices; the rest go next run.
    private const int BatchSize = 200;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            // Let the app finish starting (and migrating) first.
            await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken);

            using var timer = new PeriodicTimer(Interval);

            do
            {
                try
                {
                    var sent = await RunOnceAsync(scopes, DateTime.UtcNow, stoppingToken);

                    if (sent > 0)
                    {
                        logger.LogInformation("Sent {Count} subscription notice(s).", sent);
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    // One bad run must not stop the worker.
                    logger.LogError(exception, "Sending subscription notices failed.");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
    }

    // Public so it can be run directly (tests, admin tools).
    public static async Task<int> RunOnceAsync(
        IServiceScopeFactory scopes,
        DateTime nowUtc,
        CancellationToken cancellationToken = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<ApplicationDbContext>>();
        var notifications = scope.ServiceProvider.GetRequiredService<NotificationService>();

        await using var context = await factory.CreateDbContextAsync(cancellationToken);

        var soon = nowUtc.AddDays(BillingCycle.ReminderDays);
        var soonWeekly = nowUtc.AddDays(BillingCycle.ReminderDaysFor(BillingInterval.Weekly));

        var due = await context.GroupMembers
            .Where(member =>
                member.Role == GroupRole.Student &&
                member.Status == GroupMemberStatus.Active &&
                member.PaidUntilUtc != null &&
                !member.Group.IsArchived &&
                member.Group.SuspendedAtUtc == null &&
                (
                    // Ended, and not told yet for this period.
                    (member.PaidUntilUtc <= nowUtc &&
                     member.LapseNoticeForUtc != member.PaidUntilUtc) ||

                    // Ending soon, and not reminded yet for this period.
                    (member.PaidUntilUtc > nowUtc &&
                     member.PaidUntilUtc <= (member.Group.BillingInterval == BillingInterval.Weekly ? soonWeekly : soon) &&
                     member.RenewalReminderForUtc != member.PaidUntilUtc)
                ))
            .OrderBy(member => member.PaidUntilUtc)
            .Take(BatchSize)
            .Select(member => new
            {
                Member = member,
                member.Group.WorkspaceId,
                GroupName = member.Group.Name,
                member.Group.JoinFeeEgp,
                member.Group.RenewalDay,
                member.Group.BillingInterval
            })
            .ToListAsync(cancellationToken);

        var sent = 0;

        foreach (var row in due)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var member = row.Member;
            var paidUntil = DateTime.SpecifyKind(member.PaidUntilUtc!.Value, DateTimeKind.Utc);
            var lapsed = paidUntil <= nowUtc;
            var link = $"/groups/{member.GroupId}/classroom";
            var fee = row.JoinFeeEgp.ToString("0.##");

            string title, message;

            if (lapsed)
            {
                var coveredUntil = BillingCycle.PeriodEndAfter(row.BillingInterval, row.RenewalDay, nowUtc);
                var until = BillingCycle.IsForever(coveredUntil)
                    ? "for good"
                    : $"until {Local(coveredUntil):d MMM yyyy}";
                title = $"{row.GroupName}: access locked, payment due";
                message = $"Your subscription to {row.GroupName} ended on {Local(paidUntil):d MMM yyyy}, " +
                          $"so the group is locked. Pay {fee} EGP to unlock it {until}.";
            }
            else
            {
                title = $"{row.GroupName}: subscription renews soon";
                message = $"Your subscription to {row.GroupName} ends on {Local(paidUntil):d MMM yyyy, HH:mm}. " +
                          $"Renew for {fee} EGP before then to keep access to lessons, homework and quizzes.";
            }

            try
            {
                await notifications.CreateAsync(
                    row.WorkspaceId,
                    member.UserId,
                    NotificationType.System,
                    Truncate(title, 150),
                    Truncate(message, 1000),
                    link);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Skip this one; marking it sent would lose the notice.
                scope.ServiceProvider.GetRequiredService<ILogger<SubscriptionReminderService>>()
                    .LogWarning(exception, "Subscription notice for member {MemberId} failed.", member.Id);
                continue;
            }

            if (lapsed)
            {
                member.LapseNoticeForUtc = member.PaidUntilUtc;
            }
            else
            {
                member.RenewalReminderForUtc = member.PaidUntilUtc;
            }

            await context.SaveChangesAsync(cancellationToken);
            sent++;
        }

        return sent;
    }

    private static DateTime Local(DateTime utc) => ClassBridge.Client.Services.WorkspaceTime.ToLocal(utc);

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..(max - 1)] + "…";
}
