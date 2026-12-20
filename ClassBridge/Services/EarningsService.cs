using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// What a teacher has been paid: the paid payments of the groups of their own
// workspace, the platform fee taken, and what is left.
public sealed partial class EarningsService(
    IDbContextFactory<ApplicationDbContext> contextFactory,
    AuthenticationStateProvider authentication,
    IDataProtectionProvider dataProtection,
    ILogger<EarningsService> logger) : IEarningsGateway
{
    private const int MaxListed = 300;
    private const int GraphMonths = 12;

    private sealed record Details(string Holder, string Account, string? Bank);

    // The same protector the referrers' withdrawal details use.
    private IDataProtector Protector => dataProtection.CreateProtector("ClassBridge.Withdrawals");

    private async Task<string> TeacherIdAsync()
    {
        var user = (await authentication.GetAuthenticationStateAsync()).User;
        var teacherId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (user.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(teacherId) ||
            !user.IsInRole(AppRoles.Teacher))
        {
            throw new AdminOperationException(403, "Only teachers can do this.");
        }
        return teacherId;
    }

    // Per group of this teacher: what is waiting to be paid out, and whether payout is open.
    private static async Task<(decimal Available, decimal OnHold, decimal PaidOut)> BalancesAsync(
        ApplicationDbContext db, int workspaceId)
    {
        var groups = await db.Groups.AsNoTracking().Where(g => g.WorkspaceId == workspaceId)
            .Select(g => new { g.Id, Unlocked = g.PayoutUnlockedAtUtc != null }).ToListAsync();
        var ids = groups.Select(g => g.Id).ToList();

        var earned = await db.GroupPayments.AsNoTracking()
            .Where(p => p.Status == GroupPaymentStatus.Paid && ids.Contains(p.GroupId))
            .GroupBy(p => p.GroupId)
            .Select(g => new { GroupId = g.Key, Net = g.Sum(p => p.AmountEgp - p.PlatformFeeEgp) })
            .ToDictionaryAsync(x => x.GroupId, x => x.Net);
        var sent = await db.GroupPayouts.AsNoTracking().Where(p => ids.Contains(p.GroupId))
            .GroupBy(p => p.GroupId)
            .Select(g => new { GroupId = g.Key, Amount = g.Sum(p => p.AmountEgp) })
            .ToDictionaryAsync(x => x.GroupId, x => x.Amount);

        decimal available = 0, onHold = 0;
        foreach (var group in groups)
        {
            var due = Math.Max(0m, earned.GetValueOrDefault(group.Id) - sent.GetValueOrDefault(group.Id));
            if (group.Unlocked) available += due; else onHold += due;
        }
        return (available, onHold, sent.Values.Sum());
    }

    public async Task<AdminActionResult> SaveWithdrawalAsync(SaveWithdrawalRequest request)
    {
        var teacherId = await TeacherIdAsync();
        var validation = new List<System.ComponentModel.DataAnnotations.ValidationResult>();
        if (!System.ComponentModel.DataAnnotations.Validator.TryValidateObject(request,
                new System.ComponentModel.DataAnnotations.ValidationContext(request), validation, true))
        {
            throw new AdminOperationException(400, string.Join(" ", validation.Select(r => r.ErrorMessage)));
        }

        var holder = request.HolderName.Trim();
        var account = request.Account.Trim();
        var bank = string.IsNullOrWhiteSpace(request.BankName) ? null : request.BankName.Trim();
        var compact = account.Replace(" ", "").Replace("-", "");

        switch (request.Method)
        {
            case WithdrawalMethods.Wallet:
                if (!EgyptianMobile().IsMatch(compact))
                    throw new AdminOperationException(400, "Enter an Egyptian mobile number, for example 01012345678.");
                if (bank is not null && !WalletProviders.All.Contains(bank))
                    throw new AdminOperationException(400, "Choose one of the listed wallets.");
                account = compact;
                break;
            case WithdrawalMethods.InstaPay:
                if (!EgyptianMobile().IsMatch(compact) && !InstaPayAddress().IsMatch(account))
                    throw new AdminOperationException(400, "Enter an InstaPay address (name@instapay) or the mobile number linked to it.");
                if (EgyptianMobile().IsMatch(compact)) account = compact;
                bank = null;
                break;
            case WithdrawalMethods.Bank:
                if (bank is null) throw new AdminOperationException(400, "Enter the bank's name.");
                if (!BankAccount().IsMatch(compact))
                    throw new AdminOperationException(400, "Enter the account number or IBAN (8 to 34 letters and digits).");
                account = compact.ToUpperInvariant();
                break;
            default:
                throw new AdminOperationException(400, "Choose InstaPay, mobile wallet or bank account.");
        }

        await using var db = await contextFactory.CreateDbContextAsync();
        var row = await db.TeacherWithdrawals.SingleOrDefaultAsync(w => w.UserId == teacherId);
        if (row is null) db.TeacherWithdrawals.Add(row = new TeacherWithdrawal { UserId = teacherId });
        row.Method = request.Method;
        row.DetailsProtected = Protector.Protect(JsonSerializer.Serialize(new Details(holder, account, bank)));
        row.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();

        return new AdminActionResult { Message = "Your withdrawal method is saved." };
    }

    public async Task<AdminActionResult> RequestWithdrawalAsync()
    {
        var teacherId = await TeacherIdAsync();
        await using var db = await contextFactory.CreateDbContextAsync();

        // Serializable, so a payout recorded at the same moment is not missed.
        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable)
            : null;

        var row = await db.TeacherWithdrawals.SingleOrDefaultAsync(w => w.UserId == teacherId);
        if (row?.Method is null) throw new AdminOperationException(400, "Set up a withdrawal method first.");
        if (row.RequestedEgp is not null)
            throw new AdminOperationException(409, "A withdrawal is already waiting to be sent.");

        var workspaceId = await db.Workspaces.AsNoTracking()
            .Where(w => w.IsActive && w.OwnerUserId == teacherId).OrderBy(w => w.Id)
            .Select(w => w.Id).FirstOrDefaultAsync();
        var (available, _, _) = await BalancesAsync(db, workspaceId);
        if (available < WithdrawalRules.MinimumEgp)
            throw new AdminOperationException(400, $"You can withdraw once {WithdrawalRules.MinimumEgp:N2} EGP is available.");

        row.RequestedEgp = available;
        row.RequestedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();
        if (transaction is not null) await transaction.CommitAsync();

        return new AdminActionResult
        {
            Message = $"You asked to withdraw {available:N2} EGP. ClassBridge will send it to your withdrawal method."
        };
    }

    // The teacher sees only the end of the account number; admins see all of it.
    internal WithdrawalInfo? Read(TeacherWithdrawal? row, bool full)
    {
        if (row?.Method is null || row.DetailsProtected is null) return null;
        try
        {
            var details = JsonSerializer.Deserialize<Details>(Protector.Unprotect(row.DetailsProtected))!;
            return new WithdrawalInfo
            {
                Method = row.Method,
                HolderName = details.Holder,
                Account = full ? details.Account : "•••• " + details.Account[^Math.Min(4, details.Account.Length)..],
                BankName = details.Bank,
                UpdatedAtUtc = row.UpdatedAtUtc is { } at ? DateTime.SpecifyKind(at, DateTimeKind.Utc) : null
            };
        }
        catch (Exception exception) when (exception is System.Security.Cryptography.CryptographicException or JsonException)
        {
            logger.LogError(exception, "A teacher's withdrawal details cannot be read.");
            return null;
        }
    }

    [GeneratedRegex(@"^01[0125]\d{8}$")]
    private static partial Regex EgyptianMobile();

    [GeneratedRegex(@"^[A-Za-z0-9._-]{3,60}@[A-Za-z]{3,30}$")]
    private static partial Regex InstaPayAddress();

    [GeneratedRegex(@"^[A-Za-z0-9]{8,34}$")]
    private static partial Regex BankAccount();

    public async Task<EarningsView> GetAsync(IReadOnlyCollection<int> groupIds, DateOnly? from, DateOnly? to)
    {
        var user = (await authentication.GetAuthenticationStateAsync()).User;
        var teacherId = user.FindFirstValue(ClaimTypes.NameIdentifier);

        if (user.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(teacherId) ||
            !user.IsInRole(AppRoles.Teacher))
        {
            throw new UnauthorizedAccessException();
        }

        await using var db = await contextFactory.CreateDbContextAsync();

        var workspace = await db.Workspaces.AsNoTracking()
            .Where(w => w.IsActive && w.OwnerUserId == teacherId)
            .OrderBy(w => w.Id)
            .Select(w => new { w.Id, w.TimeZoneId, w.CreatedAtUtc })
            .FirstOrDefaultAsync() ?? throw new UnauthorizedAccessException();

        var groups = await db.Groups.AsNoTracking()
            .Where(g => g.WorkspaceId == workspace.Id)
            .OrderBy(g => g.IsArchived).ThenBy(g => g.Name)
            .Select(g => new EarningsGroupOption { Id = g.Id, Name = g.Name, IsArchived = g.IsArchived })
            .ToListAsync();

        // Only groups of this workspace can be asked for.
        var allowed = groups.Select(g => g.Id).ToHashSet();
        var chosen = groupIds.Where(allowed.Contains).Distinct().ToList();
        if (chosen.Count == 0) chosen = [.. allowed];

        var paid = db.GroupPayments.AsNoTracking()
            .Where(p => p.Status == GroupPaymentStatus.Paid && chosen.Contains(p.GroupId));

        // The dates are the teacher's local days.
        var tz = workspace.TimeZoneId;
        var fromUtc = from is { } f ? WorkspaceTime.ToUtc(f.ToDateTime(TimeOnly.MinValue), tz) : (DateTime?)null;
        var toUtc = to is { } t ? WorkspaceTime.ToUtc(t.AddDays(1).ToDateTime(TimeOnly.MinValue), tz) : (DateTime?)null;

        var ranged = paid;
        if (fromUtc is { } start) ranged = ranged.Where(p => (p.PaidAtUtc ?? p.CreatedAtUtc) >= start);
        if (toUtc is { } end) ranged = ranged.Where(p => (p.PaidAtUtc ?? p.CreatedAtUtc) < end);

        var totals = await ranged
            .GroupBy(_ => 1)
            .Select(g => new { Count = g.Count(), Gross = g.Sum(p => p.AmountEgp), Fee = g.Sum(p => p.PlatformFeeEgp) })
            .FirstOrDefaultAsync();

        var rows = await ranged
            .OrderByDescending(p => p.PaidAtUtc ?? p.CreatedAtUtc)
            .Take(MaxListed)
            .Select(p => new
            {
                p.Id, At = p.PaidAtUtc ?? p.CreatedAtUtc, Student = p.StudentUser.FullName,
                p.GroupId, GroupName = p.Group.Name, p.Kind, p.AmountEgp, p.PlatformFeeEgp
            })
            .ToListAsync();

        var view = new EarningsView
        {
            Groups = groups,
            TimeZoneId = tz,
            PaymentCount = totals?.Count ?? 0,
            TotalGrossEgp = totals?.Gross ?? 0,
            TotalFeeEgp = totals?.Fee ?? 0,
            PaymentsTruncated = (totals?.Count ?? 0) > rows.Count,
            Payments = rows.Select(r => new EarningsPayment
            {
                Id = r.Id,
                PaidAtUtc = DateTime.SpecifyKind(r.At, DateTimeKind.Utc),
                StudentName = string.IsNullOrWhiteSpace(r.Student) ? "Student" : r.Student,
                GroupId = r.GroupId,
                GroupName = r.GroupName,
                Kind = r.Kind.ToString(),
                GrossEgp = r.AmountEgp,
                PlatformFeeEgp = r.PlatformFeeEgp,
                NetEgp = r.AmountEgp - r.PlatformFeeEgp
            }).ToList()
        };
        view.TotalNetEgp = view.TotalGrossEgp - view.TotalFeeEgp;

        var (available, onHold, paidOut) = await BalancesAsync(db, workspace.Id);
        var withdrawal = await db.TeacherWithdrawals.AsNoTracking().SingleOrDefaultAsync(w => w.UserId == teacherId);
        view.AvailableEgp = available;
        view.OnHoldEgp = onHold;
        view.PaidOutEgp = paidOut;
        view.Withdrawal = Read(withdrawal, full: false);
        view.RequestedEgp = withdrawal?.RequestedEgp;
        view.RequestedAtUtc = withdrawal?.RequestedAtUtc is { } asked ? DateTime.SpecifyKind(asked, DateTimeKind.Utc) : null;

        // The graphs: the last twelve local months, whatever the dates above say.
        var nowLocal = WorkspaceTime.ToLocal(DateTime.UtcNow, tz);
        var firstLocal = new DateTime(nowLocal.Year, nowLocal.Month, 1).AddMonths(-(GraphMonths - 1));

        // Nothing before the month the teacher joined.
        var joinedLocal = WorkspaceTime.ToLocal(DateTime.SpecifyKind(workspace.CreatedAtUtc, DateTimeKind.Utc), tz);
        var joinedMonth = new DateTime(joinedLocal.Year, joinedLocal.Month, 1);
        if (joinedMonth > firstLocal) firstLocal = joinedMonth;
        var months = ((nowLocal.Year - firstLocal.Year) * 12) + nowLocal.Month - firstLocal.Month + 1;
        var graphStartUtc = WorkspaceTime.ToUtc(firstLocal, tz);

        var money = await paid
            .Where(p => (p.PaidAtUtc ?? p.CreatedAtUtc) >= graphStartUtc)
            .Select(p => new { At = p.PaidAtUtc ?? p.CreatedAtUtc, Net = p.AmountEgp - p.PlatformFeeEgp })
            .ToListAsync();

        var joined = await db.GroupMembers.AsNoTracking()
            .Where(m => chosen.Contains(m.GroupId) && m.Role == GroupRole.Student && m.JoinedAtUtc >= graphStartUtc)
            .Select(m => m.JoinedAtUtc)
            .ToListAsync();

        for (var i = 0; i < months; i++)
        {
            var month = firstLocal.AddMonths(i);
            var key = (month.Year, month.Month);

            view.Months.Add(new EarningsMonth
            {
                MonthStartUtc = DateTime.SpecifyKind(month, DateTimeKind.Utc),
                Label = month.ToString("MMM yy", CultureInfo.InvariantCulture),
                NetEgp = money.Where(m => Key(m.At, tz) == key).Sum(m => m.Net),
                NewStudents = joined.Count(j => Key(j, tz) == key)
            });
        }

        return view;
    }

    private static (int Year, int Month) Key(DateTime utc, string zone)
    {
        var local = WorkspaceTime.ToLocal(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);
        return (local.Year, local.Month);
    }
}
