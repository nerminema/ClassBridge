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
    public const int RenewalWindowDays = 7;

    // 128 random bits, so a link cannot be guessed.
    public static string NewJoinToken() =>
        Convert.ToHexString(RandomNumberGenerator.GetBytes(16))
            .ToLowerInvariant();

    // The first renewal day (at 00:00 UTC) after the given moment. A
    // student who pays today is covered until then.
    public static DateTime NextRenewalAfter(DateTime fromUtc, int renewalDay)
    {
        var day = Math.Clamp(
            renewalDay,
            GroupPricing.MinRenewalDay,
            GroupPricing.MaxRenewalDay);

        var candidate = new DateTime(
            fromUtc.Year,
            fromUtc.Month,
            day,
            0,
            0,
            0,
            DateTimeKind.Utc);

        return candidate > fromUtc ? candidate : candidate.AddMonths(1);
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

    // Active students whose current paid period is covered by a payment.
    // Students the teacher added by hand are not counted: they paid nothing.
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
                payment.PeriodEndUtc > nowUtc));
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
