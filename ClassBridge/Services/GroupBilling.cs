using System.Security.Cryptography;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// The money rules of a group, kept in one place: when a subscription
// renews, who has lapsed, and when the teacher's earnings are released.
public static class GroupBilling
{
    // A student can renew this many days before the paid period ends.
    public const int RenewalWindowDays = BillingCycle.RenewalWindowDays;

    // 128 random bits, so a link cannot be guessed.
    public static string NewJoinToken() =>
        Convert.ToHexString(RandomNumberGenerator.GetBytes(16))
            .ToLowerInvariant();

    // The first renewal day (at 00:00 in Cairo) after the given moment, for a
    // monthly group. A student who pays today is covered until then.
    public static DateTime NextRenewalAfter(DateTime fromUtc, int renewalDay) =>
        BillingCycle.PeriodEndAfter(BillingInterval.Monthly, renewalDay, fromUtc);

    // Where a payment made at fromUtc ends for this group's plan. One-time
    // and per-lesson groups never lapse (BillingCycle.Forever).
    public static DateTime PeriodEndAfter(Group group, DateTime fromUtc) =>
        BillingCycle.PeriodEndAfter(group.BillingInterval, group.RenewalDay, fromUtc);

    // Where a student's paid period lands when a group's plan changes, or
    // when they are moved to a group with another plan:
    //  - per-lesson: joining is free, so every active student is in;
    //  - one-time: students who are paid up now keep access for good;
    //  - recurring: "for good" becomes the end of the current cycle, so
    //    nobody is locked out the moment the plan changes.
    public static DateTime? ConvertPaidUntil(
        DateTime? paidUntilUtc,
        BillingInterval interval,
        int renewalDay,
        DateTime nowUtc)
    {
        if (interval == BillingInterval.PerLesson)
        {
            return BillingCycle.Forever;
        }

        if (interval == BillingInterval.OneTime)
        {
            return paidUntilUtc > nowUtc ? BillingCycle.Forever : paidUntilUtc;
        }

        return BillingCycle.IsForever(paidUntilUtc)
            ? BillingCycle.PeriodEndAfter(interval, renewalDay, nowUtc)
            : paidUntilUtc;
    }

    // Lesson ids (among the given ones) the student has paid for.
    public static Task<List<int>> BoughtLessonIdsAsync(
        ApplicationDbContext context,
        string studentUserId,
        IEnumerable<int> lessonIds)
    {
        var ids = lessonIds.ToList();

        return context.GroupPayments
            .Where(payment =>
                payment.StudentUserId == studentUserId &&
                payment.Kind == GroupPaymentKind.Lesson &&
                payment.Status == GroupPaymentStatus.Paid &&
                payment.LessonId != null &&
                ids.Contains(payment.LessonId.Value))
            .Select(payment => payment.LessonId!.Value)
            .Distinct()
            .ToListAsync();
    }

    // Staff always get in. A student needs the lesson to be free/included,
    // or a paid purchase of it.
    public static async Task<bool> CanOpenLessonAsync(
        ApplicationDbContext context,
        Lesson lesson,
        GroupRole role,
        string userId)
    {
        if (role != GroupRole.Student || lesson.GroupId is not { } groupId)
        {
            return true;
        }

        var group = await context.Groups
            .AsNoTracking()
            .Where(item => item.Id == groupId)
            .Select(item => new { item.BillingInterval, item.JoinFeeEgp })
            .FirstAsync();

        var price = LessonPricing.EffectivePrice(
            lesson.PriceEgp,
            group.BillingInterval,
            group.JoinFeeEgp);

        return price <= 0 ||
            (await BoughtLessonIdsAsync(context, userId, [lesson.Id])).Count > 0;
    }

    // A student with no paid period, or one that ended, is locked out of
    // the classroom. Staff never lapse.
    public static bool IsLapsed(
        GroupRole role,
        DateTime? paidUntilUtc,
        DateTime nowUtc) =>
        role == GroupRole.Student &&
        (paidUntilUtc is null || paidUntilUtc <= nowUtc);

    public static bool CanRenew(DateTime? paidUntilUtc, DateTime nowUtc) =>
        paidUntilUtc is null ||
        paidUntilUtc <= nowUtc.AddDays(RenewalWindowDays);

    // Active students whose current paid period is covered by a payment,
    // or who bought a lesson. Students the teacher added by hand are not
    // counted: they paid nothing.
    public static Task<int> CountPayingStudentsAsync(
        ApplicationDbContext context,
        int groupId,
        DateTime nowUtc)
    {
        return context.GroupMembers.CountAsync(member =>
            member.GroupId == groupId &&
            member.Role == GroupRole.Student &&
            member.Status == GroupMemberStatus.Active &&
            context.GroupPayments.Any(payment =>
                payment.GroupId == groupId &&
                payment.StudentUserId == member.UserId &&
                payment.Status == GroupPaymentStatus.Paid &&
                // Cash never opens payouts: it brought ClassBridge no money.
                payment.CashRecordedByUserId == null &&
                (payment.PeriodEndUtc > nowUtc ||
                 payment.Kind == GroupPaymentKind.Lesson)));
    }

    // Earnings are released the first time enough students have paid, and
    // stay released. The caller saves the context.
    public static async Task RefreshPayoutUnlockAsync(
        ApplicationDbContext context,
        Group group,
        DateTime nowUtc)
    {
        if (group.PayoutUnlockedAtUtc is not null)
        {
            return;
        }

        var paying = await CountPayingStudentsAsync(
            context,
            group.Id,
            nowUtc);

        if (paying >= group.MinStudentsForPayout)
        {
            group.PayoutUnlockedAtUtc = nowUtc;
        }
    }
}
