using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// The money the organization's teachers' groups bring in, withdrawals by its
// owner, and the payslips it sends its teachers. A payslip is a record only:
// no money moves through it.
public sealed class OrganizationMoneyService(
    IDbContextFactory<ApplicationDbContext> contextFactory,
    EarningsService earnings,
    NotificationService notifications,
    AuthenticationStateProvider authentication,
    ILogger<OrganizationMoneyService> logger) : IOrganizationMoneyGateway
{
    private const int MaxPayslips = 500;

    // A payment counts for the teacher it is stamped with, else the group's
    // teacher.
    private static IQueryable<GroupPayment> CreditedTo(IQueryable<GroupPayment> payments, string teacherUserId) =>
        payments.Where(p => p.TeacherUserId == teacherUserId ||
                            (p.TeacherUserId == null && p.Group.OwnerUserId == teacherUserId));

    private static IQueryable<GroupPayment> PaidIn(ApplicationDbContext db, IReadOnlyCollection<int> workspaceIds) =>
        db.GroupPayments.AsNoTracking()
            .Where(p => p.Status == GroupPaymentStatus.Paid && workspaceIds.Contains(p.Group.WorkspaceId));

    public async Task<OrganizationEarningsView> GetEarningsAsync(
        string? teacherUserId, IReadOnlyCollection<int> groupIds, DateOnly? from, DateOnly? to)
    {
        var user = await UserAsync();
        await using var db = await contextFactory.CreateDbContextAsync();
        var scope = await OrganizationAccess.ResolveAsync(db, user, OrganizationPermission.Money);
        var teachers = await OrganizationAccess.TeachersAsync(db, scope.OrganizationId);

        var selected = string.IsNullOrWhiteSpace(teacherUserId)
            ? null
            : teachers.FirstOrDefault(t => t.UserId == teacherUserId)
              ?? throw Error(404, "That teacher was not found in your organization.");

        var workspaceIds = teachers.Select(t => t.WorkspaceId).ToList();
        var startedAtUtc = await db.Organizations.AsNoTracking()
            .Where(o => o.Id == scope.OrganizationId)
            .Select(o => o.CreatedAtUtc)
            .FirstAsync();

        var paid = PaidIn(db, workspaceIds);
        if (selected is not null) paid = CreditedTo(paid, selected.UserId);

        var groupQuery = db.Groups.AsNoTracking().Where(g => workspaceIds.Contains(g.WorkspaceId));
        if (selected is not null)
        {
            // Theirs now, and those they taught that still hold their payments.
            groupQuery = groupQuery.Where(g => g.WorkspaceId == selected.WorkspaceId ||
                                               paid.Any(p => p.GroupId == g.Id));
        }

        var groups = await groupQuery
            .OrderBy(g => g.IsArchived).ThenBy(g => g.Name)
            .Select(g => new { g.Id, g.Name, g.IsArchived, g.WorkspaceId })
            .ToListAsync();

        var allowed = groups.Select(g => g.Id).ToHashSet();
        var chosen = groupIds.Where(allowed.Contains).Distinct().ToList();
        if (chosen.Count == 0) chosen = [.. allowed];
        var taught = groups
            .Where(g => chosen.Contains(g.Id) && (selected is null || g.WorkspaceId == selected.WorkspaceId))
            .Select(g => g.Id)
            .ToList();

        var scoped = paid.Where(p => chosen.Contains(p.GroupId));
        var view = await EarningsService.BuildViewAsync(
            db, scoped, taught, from, to, scope.TimeZoneId, startedAtUtc);

        var names = teachers.ToDictionary(t => t.UserId, t => t.FullName);
        var byWorkspace = teachers.ToDictionary(t => t.WorkspaceId, t => t.FullName);

        view.Groups = groups.Select(g => new EarningsGroupOption
        {
            Id = g.Id,
            Name = selected is null ? $"{g.Name} · {byWorkspace.GetValueOrDefault(g.WorkspaceId)}" : g.Name,
            IsArchived = g.IsArchived
        }).ToList();

        foreach (var payment in view.Payments)
        {
            payment.TeacherName = names.GetValueOrDefault(payment.TeacherUserId ?? "");
        }

        var sums = await EarningsService.Between(scoped, from, to, scope.TimeZoneId)
            .Select(p => new { Teacher = p.TeacherUserId ?? p.Group.OwnerUserId, p.AmountEgp, p.PlatformFeeEgp })
            .GroupBy(p => p.Teacher)
            .Select(g => new
            {
                Teacher = g.Key,
                Count = g.Count(),
                Gross = g.Sum(p => p.AmountEgp),
                Fee = g.Sum(p => p.PlatformFeeEgp)
            })
            .ToListAsync();

        var perTeacher = (selected is null ? teachers : [selected])
            .Select(t =>
            {
                var sum = sums.FirstOrDefault(s => s.Teacher == t.UserId);
                var gross = sum?.Gross ?? 0m;
                var fee = sum?.Fee ?? 0m;
                return new OrganizationMoneyTeacher(
                    t.UserId, t.FullName, t.IsActive, sum?.Count ?? 0, gross, fee, gross - fee);
            })
            .ToList();

        // Balances cover every group, whatever the filters say. Only the
        // owner sees where the money goes and asks for it.
        if (scope.IsOwner)
        {
            await earnings.FillWithdrawalAsync(db, view, scope.OwnerUserId, workspaceIds);
            view.CanWithdraw = true;
        }
        else
        {
            (view.AvailableEgp, view.OnHoldEgp, view.PaidOutEgp, _) =
                await EarningsService.BalancesAsync(db, workspaceIds);
            view.CanWithdraw = false;
        }

        return new OrganizationEarningsView
        {
            Money = view,
            Teachers = perTeacher,
            Options = teachers.Select(t => new PayslipTeacherOption(t.UserId, t.FullName, t.IsActive)).ToList()
        };
    }

    // ---------------------------------------------------------- withdrawing

    public async Task<AdminActionResult> SaveWithdrawalAsync(SaveWithdrawalRequest request)
    {
        var scope = await OwnerAsync();
        return await earnings.SaveWithdrawalForAsync(scope.OwnerUserId, request);
    }

    public async Task<AdminActionResult> RequestWithdrawalAsync()
    {
        var scope = await OwnerAsync();
        return await earnings.RequestWithdrawalForAsync(scope.OwnerUserId, db => db.Workspaces.AsNoTracking()
            .Where(w => w.OrganizationId == scope.OrganizationId)
            .Select(w => w.Id)
            .ToListAsync());
    }

    private async Task<OrganizationScope> OwnerAsync()
    {
        var user = await UserAsync();
        await using var db = await contextFactory.CreateDbContextAsync();
        return await OrganizationAccess.ResolveAsync(db, user, OrganizationPermission.Owner);
    }

    // ------------------------------------------------------------- payslips

    public async Task<OrganizationPayslips> GetPayslipsAsync()
    {
        var user = await UserAsync();
        await using var db = await contextFactory.CreateDbContextAsync();
        var scope = await OrganizationAccess.ResolveAsync(db, user, OrganizationPermission.Money);
        var teachers = await OrganizationAccess.TeachersAsync(db, scope.OrganizationId);
        var names = teachers.ToDictionary(t => t.UserId, t => t.FullName);

        var rows = await db.Payslips.AsNoTracking()
            .Include(p => p.Lines)
            .Where(p => p.OrganizationId == scope.OrganizationId)
            .OrderByDescending(p => p.SentAtUtc)
            .Take(MaxPayslips)
            .ToListAsync();

        return new OrganizationPayslips(
            Today(scope.TimeZoneId),
            teachers.Select(t => new PayslipTeacherOption(t.UserId, t.FullName, t.IsActive)).ToList(),
            rows.Select(p => Item(p, names.GetValueOrDefault(p.TeacherUserId, "Teacher"), showWorking: true)).ToList());
    }

    public async Task<PayslipPreview> PreviewPayslipAsync(string teacherUserId, DateOnly from, DateOnly to)
    {
        var user = await UserAsync();
        await using var db = await contextFactory.CreateDbContextAsync();
        var scope = await OrganizationAccess.ResolveAsync(db, user, OrganizationPermission.Money);
        var teacher = await OrganizationAccess.RequireTeacherAsync(db, scope, teacherUserId);
        CheckPeriod(scope, from, to);

        var (lines, payments) = await BaseAsync(db, scope, teacher.UserId, from, to);
        var overlapping = await OverlappingAsync(db, scope.OrganizationId, teacher.UserId, from, to);

        return new PayslipPreview(
            lines.Sum(l => l.NetEgp), payments, lines,
            overlapping.Select(p => Item(p, teacher.FullName, showWorking: true)).ToList());
    }

    public async Task<int> SendPayslipAsync(NewPayslip request)
    {
        var user = await UserAsync();
        var problems = new List<ValidationResult>();
        if (!Validator.TryValidateObject(request, new ValidationContext(request), problems, validateAllProperties: true))
            throw Error(400, string.Join(" ", problems.Select(p => p.ErrorMessage)));

        await using var db = await contextFactory.CreateDbContextAsync();
        var scope = await OrganizationAccess.ResolveAsync(db, user, OrganizationPermission.Money);
        var teacher = await OrganizationAccess.RequireTeacherAsync(db, scope, request.TeacherUserId);
        CheckPeriod(scope, request.From, request.To);

        decimal? percent = null;
        if (request.Method == PayslipMethod.Percent)
        {
            percent = Math.Round(request.Percent ?? 0m, 2, MidpointRounding.AwayFromZero);
            if (percent < PayslipRules.MinPercent || percent > PayslipRules.MaxPercent)
                throw Error(400, "Enter a percentage between 0.01 and 100.");
        }
        else if (request.Method != PayslipMethod.Manual)
        {
            throw Error(400, "Choose a percentage or an amount.");
        }

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();

        // Serializable, so two payslips for the same days cannot slip past
        // the overlap check together.
        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable)
            : null;

        // Always worked out again here, never taken from the page.
        var (lines, _) = await BaseAsync(db, scope, teacher.UserId, request.From, request.To);
        var baseNet = lines.Sum(l => l.NetEgp);

        decimal amount;
        if (percent is { } share)
        {
            amount = PayslipRules.Share(baseNet, share);
            if (amount < PayslipRules.MinAmountEgp)
                throw Error(400, "This teacher's groups earned nothing in these days, so there is no share to send.");
        }
        else
        {
            amount = Math.Round(request.AmountEgp ?? 0m, 2, MidpointRounding.AwayFromZero);
            if (amount < PayslipRules.MinAmountEgp || amount > PayslipRules.MaxAmountEgp)
                throw Error(400, "Enter an amount between 0.01 and 10,000,000 EGP.");
        }

        if (!request.AllowOverlap &&
            (await OverlappingAsync(db, scope.OrganizationId, teacher.UserId, request.From, request.To)).Count > 0)
        {
            throw Error(409, "Some of these days are already on another payslip for this teacher.");
        }

        var payslip = new Payslip
        {
            OrganizationId = scope.OrganizationId,
            TeacherUserId = teacher.UserId,
            PeriodFrom = request.From,
            PeriodTo = request.To,
            Method = request.Method,
            Percent = percent,
            BaseNetEgp = baseNet,
            AmountEgp = amount,
            Note = note,
            CreatedByUserId = scope.UserId,
            SentAtUtc = DateTime.UtcNow,
            Lines = lines.Select(l => new PayslipLine
            {
                GroupId = l.GroupId,
                GroupName = l.GroupName,
                NetEgp = l.NetEgp
            }).ToList()
        };
        db.Payslips.Add(payslip);
        await db.SaveChangesAsync();

        OrganizationAudit.Add(db, scope.OrganizationId, user, "payslip.send", "Payslip",
            payslip.Id.ToString(CultureInfo.InvariantCulture), teacher.FullName,
            $"{Period(request.From, request.To)}: {Egp(amount)}");
        await db.SaveChangesAsync();
        if (transaction is not null) await transaction.CommitAsync();

        await NotifyAsync(teacher.UserId, "New payslip",
            $"{scope.OrganizationName} sent you a payslip for {Period(request.From, request.To)}.");

        return payslip.Id;
    }

    public async Task SetPayslipPaidAsync(int payslipId, bool paid)
    {
        var user = await UserAsync();
        await using var db = await contextFactory.CreateDbContextAsync();
        var scope = await OrganizationAccess.ResolveAsync(db, user, OrganizationPermission.Money);
        var payslip = await RequirePayslipAsync(db, scope, payslipId);

        if (payslip.CancelledAtUtc is not null) throw Error(409, "This payslip was cancelled.");
        if (paid == (payslip.PaidAtUtc is not null)) return;

        payslip.PaidAtUtc = paid ? DateTime.UtcNow : null;
        payslip.PaidByUserId = paid ? scope.UserId : null;
        OrganizationAudit.Add(db, scope.OrganizationId, user, paid ? "payslip.paid" : "payslip.unpaid", "Payslip",
            payslip.Id.ToString(CultureInfo.InvariantCulture), Egp(payslip.AmountEgp));
        await db.SaveChangesAsync();
    }

    public async Task CancelPayslipAsync(int payslipId)
    {
        var user = await UserAsync();
        await using var db = await contextFactory.CreateDbContextAsync();
        var scope = await OrganizationAccess.ResolveAsync(db, user, OrganizationPermission.Money);
        var payslip = await RequirePayslipAsync(db, scope, payslipId);

        if (payslip.CancelledAtUtc is not null) return;
        if (payslip.PaidAtUtc is not null)
            throw Error(409, "A paid payslip cannot be cancelled. Undo the payment mark first.");

        payslip.CancelledAtUtc = DateTime.UtcNow;
        OrganizationAudit.Add(db, scope.OrganizationId, user, "payslip.cancel", "Payslip",
            payslip.Id.ToString(CultureInfo.InvariantCulture), Egp(payslip.AmountEgp));
        await db.SaveChangesAsync();

        await NotifyAsync(payslip.TeacherUserId, "Payslip cancelled",
            $"{scope.OrganizationName} cancelled the payslip for {Period(payslip.PeriodFrom, payslip.PeriodTo)}.");
    }

    public async Task<TeacherPayslips> GetMyPayslipsAsync()
    {
        var user = await UserAsync();
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (user.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(userId) ||
            !user.IsInRole(AppRoles.Teacher))
            throw Error(403, "Only an organization's teachers have payslips.");

        await using var db = await contextFactory.CreateDbContextAsync();
        var member = await db.OrganizationMembers.AsNoTracking()
            .Where(m => m.UserId == userId && m.Kind == OrganizationMemberKind.Teacher)
            .Select(m => new { m.OrganizationId, m.MaySeeEarnings, m.Organization.Name })
            .FirstOrDefaultAsync()
            ?? throw Error(403, "Only an organization's teachers have payslips.");

        var rows = await db.Payslips.AsNoTracking()
            .Include(p => p.Lines)
            .Where(p => p.OrganizationId == member.OrganizationId && p.TeacherUserId == userId)
            .OrderByDescending(p => p.SentAtUtc)
            .Take(MaxPayslips)
            .ToListAsync();

        return new TeacherPayslips(member.Name, member.MaySeeEarnings,
            rows.Select(p => Item(p, "", member.MaySeeEarnings)).ToList());
    }

    // ------------------------------------------------------------ plumbing

    private static DateOnly Today(string timeZone) =>
        DateOnly.FromDateTime(WorkspaceTime.ToLocal(DateTime.UtcNow, timeZone));

    private static void CheckPeriod(OrganizationScope scope, DateOnly from, DateOnly to)
    {
        if (from == default || to == default) throw Error(400, "Choose the first and last day.");
        if (from > to) throw Error(400, "The first day must be before the last day.");
        if (to > Today(scope.TimeZoneId)) throw Error(400, "A payslip cannot cover days still to come.");
        if (from.Year < 2000) throw Error(400, "Choose a later first day.");
    }

    // Each group's share of the teacher's money in the period, after the fee.
    private static async Task<(List<PayslipLineItem> Lines, int Payments)> BaseAsync(
        ApplicationDbContext db, OrganizationScope scope, string teacherUserId, DateOnly from, DateOnly to)
    {
        var workspaceIds = (await OrganizationAccess.TeachersAsync(db, scope.OrganizationId))
            .Select(t => t.WorkspaceId).ToList();

        var rows = await EarningsService
            .Between(CreditedTo(PaidIn(db, workspaceIds), teacherUserId), from, to, scope.TimeZoneId)
            .Select(p => new { p.GroupId, GroupName = p.Group.Name, p.AmountEgp, p.PlatformFeeEgp })
            .ToListAsync();

        var lines = rows.GroupBy(r => (r.GroupId, r.GroupName))
            .Select(g => new PayslipLineItem(g.Key.GroupId, g.Key.GroupName,
                g.Sum(r => r.AmountEgp - r.PlatformFeeEgp)))
            .OrderBy(l => l.GroupName)
            .ToList();

        return (lines, rows.Count);
    }

    // Other payslips, not cancelled, sharing at least one day.
    private static Task<List<Payslip>> OverlappingAsync(
        ApplicationDbContext db, int organizationId, string teacherUserId, DateOnly from, DateOnly to) =>
        db.Payslips.AsNoTracking()
            .Include(p => p.Lines)
            .Where(p => p.OrganizationId == organizationId && p.TeacherUserId == teacherUserId &&
                        p.CancelledAtUtc == null && p.PeriodFrom <= to && p.PeriodTo >= from)
            .OrderBy(p => p.PeriodFrom)
            .ToListAsync();

    private static async Task<Payslip> RequirePayslipAsync(
        ApplicationDbContext db, OrganizationScope scope, int payslipId) =>
        await db.Payslips.FirstOrDefaultAsync(p => p.Id == payslipId && p.OrganizationId == scope.OrganizationId)
        ?? throw Error(404, "That payslip was not found in your organization.");

    private static PayslipItem Item(Payslip p, string teacherName, bool showWorking) => new(
        p.Id, p.TeacherUserId, teacherName, p.PeriodFrom, p.PeriodTo,
        showWorking ? p.Method : null,
        showWorking ? p.Percent : null,
        showWorking ? p.BaseNetEgp : null,
        p.AmountEgp, p.Note,
        Utc(p.SentAtUtc),
        p.PaidAtUtc is { } paid ? Utc(paid) : null,
        p.CancelledAtUtc is { } cancelled ? Utc(cancelled) : null,
        showWorking
            ? p.Lines.OrderBy(l => l.GroupName)
                .Select(l => new PayslipLineItem(l.GroupId, l.GroupName, l.NetEgp)).ToList()
            : []);

    // A notice that fails does not undo the payslip.
    private async Task NotifyAsync(string teacherUserId, string title, string message)
    {
        try
        {
            await notifications.CreateAsync(null, teacherUserId, NotificationType.Payment,
                title, message, "/teacher/payslips");
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The payslip notice could not be sent");
        }
    }

    private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static string Period(DateOnly from, DateOnly to) =>
        $"{from.ToString("dd MMM yyyy", CultureInfo.InvariantCulture)} to {to.ToString("dd MMM yyyy", CultureInfo.InvariantCulture)}";

    private static string Egp(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture) + " EGP";

    private async Task<ClaimsPrincipal> UserAsync() =>
        (await authentication.GetAuthenticationStateAsync()).User;

    private static OrganizationOperationException Error(int status, string message) => new(status, message);
}
