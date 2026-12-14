using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// A referrer's part of ClassBridge's fee on one payment.
public static class ReferralShare
{
    public static decimal Of(decimal platformFee, decimal sharePercent) =>
        Math.Round(platformFee * sharePercent / 100m, 2, MidpointRounding.AwayFromZero);

    // Call once, on a new payment whose platform fee is already set. A disabled
    // referrer earns nothing new.
    public static async Task ApplyAsync(ApplicationDbContext context, GroupPayment payment, int workspaceId)
    {
        var referral = await (
            from workspace in context.Workspaces
            join link in context.ReferredTeachers on workspace.OwnerUserId equals link.TeacherUserId
            where workspace.Id == workspaceId && !link.Referrer.User.IsDisabled
            select new { link.ReferrerUserId, link.Referrer.SharePercent })
            .FirstOrDefaultAsync();

        if (referral is null) return;

        payment.ReferrerUserId = referral.ReferrerUserId;
        payment.ReferralShareEgp = Of(payment.PlatformFeeEgp, referral.SharePercent);
    }
}
