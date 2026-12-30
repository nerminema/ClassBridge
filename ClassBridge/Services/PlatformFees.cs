using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// The platform's share of student payments, and what a group's teacher is owed.
public static class PlatformFees
{
    public const decimal DefaultPercent = 10m;
    public const decimal MaxPercent = 50m;

    public static decimal FeeFor(decimal amount, decimal percent) =>
        Math.Round(amount * percent / 100m, 2, MidpointRounding.AwayFromZero);

    // An admin-granted discount lowers a teacher's percentage; it never goes
    // below zero even if the discount exceeds the standard fee.
    public static decimal EffectivePercent(decimal standardPercent, decimal? discountPercent) =>
        Math.Max(0m, standardPercent - (discountPercent ?? 0m));

    // Cash is the part of Collected the teacher took in their own hand.
    public sealed record GroupBalance(decimal Collected, decimal Fees, decimal PaidOut, int PaymentCount, decimal Cash)
    {
        // What ClassBridge holds for this group; below zero when the fees on
        // cash payments are more than what came in online.
        public decimal Net => Collected - Cash - Fees;
        public decimal Due => Math.Max(0m, Net - PaidOut);
    }

    // The percentage a new payment in this workspace is charged.
    public static async Task<decimal> PercentForAsync(ApplicationDbContext context, int workspaceId)
    {
        var standard = await context.PlatformSettings
            .Where(settings => settings.Id == 1)
            .Select(settings => (decimal?)settings.PlatformFeePercent)
            .FirstOrDefaultAsync() ?? DefaultPercent;

        var discount = await context.Workspaces
            .Where(workspace => workspace.Id == workspaceId)
            .Select(workspace => workspace.PlatformFeeDiscountPercent)
            .FirstOrDefaultAsync();

        return EffectivePercent(standard, discount);
    }

    public static async Task<GroupBalance> BalanceAsync(ApplicationDbContext context, int groupId)
    {
        var paid = await context.GroupPayments.AsNoTracking()
            .Where(p => p.GroupId == groupId && p.Status == GroupPaymentStatus.Paid)
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Collected = g.Sum(p => p.AmountEgp), Fees = g.Sum(p => p.PlatformFeeEgp), Count = g.Count(),
                Cash = g.Sum(p => p.CashRecordedByUserId == null ? 0m : p.AmountEgp)
            })
            .FirstOrDefaultAsync();

        var paidOut = await context.GroupPayouts.AsNoTracking()
            .Where(p => p.GroupId == groupId)
            .SumAsync(p => (decimal?)p.AmountEgp) ?? 0m;

        return new GroupBalance(paid?.Collected ?? 0m, paid?.Fees ?? 0m, paidOut, paid?.Count ?? 0, paid?.Cash ?? 0m);
    }
}
