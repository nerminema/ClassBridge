using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// The payments part of the parent pages. Callers must already have checked
// that the parent has a confirmed link to the child.
public static class FamilyPaymentReader
{
    private const int HistoryLimit = 200;

    public static async Task<FamilyPayments> ReadAsync(
        ApplicationDbContext db, string parentUserId, string childUserId, string childName)
    {
        var now = DateTime.UtcNow;

        var groups = await db.GroupMembers.AsNoTracking()
            .Where(m => m.UserId == childUserId && m.Role == GroupRole.Student &&
                        m.Status == GroupMemberStatus.Active && !m.Group.IsArchived)
            .OrderBy(m => m.Group.Name)
            .Select(m => new { m.Group, m.PaidUntilUtc })
            .ToListAsync();

        var result = new FamilyPayments();

        foreach (var row in groups)
        {
            var lapsed = GroupBilling.IsLapsed(GroupRole.Student, row.PaidUntilUtc, now);
            var suspended = row.Group.SuspendedAtUtc is not null;
            var canPay = !suspended && GroupBilling.CanRenew(row.PaidUntilUtc, now);
            result.Subscriptions.Add(new FamilySubscription
            {
                GroupId = row.Group.Id,
                GroupName = row.Group.Name,
                BillingInterval = row.Group.BillingInterval,
                AmountEgp = row.Group.BillingInterval == BillingInterval.PerLesson ? 0m : row.Group.JoinFeeEgp,
                PaidUntilUtc = row.PaidUntilUtc is { } until ? Utc(until) : null,
                IsLapsed = lapsed,
                IsSuspended = suspended,
                CanPay = canPay,
                // Paying early adds to the period already paid for.
                PaidUntilIfPaidNowUtc = canPay
                    ? GroupBilling.PeriodEndAfter(row.Group, lapsed ? now : Utc(row.PaidUntilUtc!.Value))
                    : Utc(row.PaidUntilUtc ?? now)
            });
        }

        result.DueNowEgp = result.Subscriptions
            .Where(s => s.IsLapsed && s.CanPay).Sum(s => s.AmountEgp);

        var groupIds = groups.Select(g => g.Group.Id).ToList();
        var lessons = await db.Lessons.AsNoTracking()
            .Where(l => l.GroupId != null && groupIds.Contains(l.GroupId.Value) && !l.IsArchived)
            .OrderByDescending(l => l.CreatedAtUtc).ThenByDescending(l => l.Id)
            .Select(l => new { l.Id, l.Title, GroupId = l.GroupId!.Value, l.PriceEgp })
            .ToListAsync();
        var bought = await GroupBilling.BoughtLessonIdsAsync(db, childUserId, lessons.Select(l => l.Id));

        foreach (var lesson in lessons.Where(l => !bought.Contains(l.Id)))
        {
            var group = groups.First(g => g.Group.Id == lesson.GroupId).Group;
            var price = LessonPricing.EffectivePrice(lesson.PriceEgp, group.BillingInterval, group.JoinFeeEgp);
            if (price <= 0) continue;
            var subscription = result.Subscriptions.First(s => s.GroupId == group.Id);
            result.Lessons.Add(new FamilyLesson
            {
                LessonId = lesson.Id, Title = lesson.Title, GroupName = group.Name, PriceEgp = price,
                CanPay = !subscription.IsLapsed && !subscription.IsSuspended
            });
        }

        // Every group counts here, including ones the child has left.
        var payments = db.GroupPayments.AsNoTracking().Where(p => p.StudentUserId == childUserId);

        result.TotalPaidEgp = await payments
            .Where(p => p.Status == GroupPaymentStatus.Paid)
            .SumAsync(p => p.AmountEgp);

        var history = await payments
            .OrderByDescending(p => p.CreatedAtUtc).ThenByDescending(p => p.Id).Take(HistoryLimit)
            .Select(p => new
            {
                p.CreatedAtUtc, p.PaidAtUtc, GroupName = p.Group.Name, p.Kind, p.AmountEgp, p.Status,
                LessonTitle = p.Lesson != null ? p.Lesson.Title : null, p.PaidByUserId, p.ProviderReference
            }).ToListAsync();

        result.History = history.Select(p => new FamilyPayment
        {
            DateUtc = Utc(p.PaidAtUtc ?? p.CreatedAtUtc), GroupName = p.GroupName,
            Kind = p.Kind switch
            {
                GroupPaymentKind.Join => "Join",
                GroupPaymentKind.Renewal => "Renewal",
                _ => "Lesson: " + (p.LessonTitle ?? "removed lesson")
            },
            AmountEgp = p.AmountEgp, Status = p.Status.ToString(), Reference = p.ProviderReference,
            PaidBy = p.PaidByUserId == parentUserId ? "You"
                : p.PaidByUserId is null || p.PaidByUserId == childUserId ? childName
                : "Another parent"
        }).ToList();

        return result;
    }

    private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
