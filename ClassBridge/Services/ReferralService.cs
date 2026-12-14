using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

/// <summary>
/// Referring accounts. Admins create them, choose their teachers and record what
/// they were paid; a referrer sees only their own figures. Admin changes are
/// written to the admin audit log.
/// </summary>
public sealed partial class ReferralService(
    IDbContextFactory<ApplicationDbContext> contextFactory,
    IServiceScopeFactory scopes,
    IDataProtectionProvider dataProtection,
    ILogger<ReferralService> logger)
{
    private sealed record Details(string Holder, string Account, string? Bank);

    private IDataProtector Protector => dataProtection.CreateProtector("ClassBridge.Withdrawals");

    // =================================================================== admin

    public async Task<AdminReferrersResponse> GetReferrersAsync(ClaimsPrincipal admin)
    {
        RequireAdmin(admin);
        await using var db = await contextFactory.CreateDbContextAsync();

        var referrers = await SummariesAsync(db, null, forAdmin: true);

        var teachers = await (
            from u in db.Users.AsNoTracking()
            join ur in db.UserRoles on u.Id equals ur.UserId
            join r in db.Roles on ur.RoleId equals r.Id
            where r.Name == AppRoles.Teacher && !u.IsDisabled && !db.ReferredTeachers.Any(t => t.TeacherUserId == u.Id)
            orderby u.FullName
            select new { u.Id, u.FullName, u.Email }).Take(2000).ToListAsync();

        return new AdminReferrersResponse
        {
            Referrers = referrers,
            FreeTeachers = teachers.Select(t => new TeacherChoice
            {
                UserId = t.Id,
                Label = string.IsNullOrWhiteSpace(t.FullName) ? t.Email ?? "Teacher" : $"{t.FullName} ({t.Email})"
            }).ToList()
        };
    }

    public async Task<ReferrerKey> CreateAsync(ClaimsPrincipal admin, CreateReferrerRequest request)
    {
        RequireAdmin(admin);
        request.FullName = (request.FullName ?? "").Trim();
        request.Email = (request.Email ?? "").Trim();
        Validate(request);

        await using var scope = scopes.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();

        if (await users.FindByEmailAsync(request.Email) is not null)
            throw Error(409, "An account already uses this email address.");

        // Roles are only seeded in Development.
        if (!await roles.RoleExistsAsync(AppRoles.Referrer))
            Check(await roles.CreateAsync(new IdentityRole(AppRoles.Referrer)));

        // No password yet: the referrer chooses one with the secret key.
        var key = NewKey();
        var account = new ApplicationUser
        {
            UserName = request.Email,
            Email = request.Email,
            FullName = request.FullName,
            RequestedRole = AppRoles.Referrer,
            RegistrationStatus = 1,
            CreatedAtUtc = DateTime.UtcNow
        };
        Check(await users.CreateAsync(account));

        await using var db = await contextFactory.CreateDbContextAsync();
        try
        {
            Check(await users.AddToRoleAsync(account, AppRoles.Referrer));
            db.Referrers.Add(new ReferrerProfile
            {
                UserId = account.Id,
                SharePercent = Math.Round(request.SharePercent, 2),
                SetupKeyHash = HashKey(key)
            });
            await db.SaveChangesAsync();
        }
        catch (Exception)
        {
            // All or nothing: a half set-up account would block this email.
            await users.DeleteAsync(account);
            throw;
        }

        await AuditAsync(admin, "referrer.create", account.Id, $"{account.Email}: {request.SharePercent:0.##}%");
        return new ReferrerKey(account.Id, account.FullName, request.Email, key);
    }

    // Replaces any earlier key. An existing password keeps working until the
    // new key is used.
    public async Task<ReferrerKey> NewKeyAsync(ClaimsPrincipal admin, string referrerUserId)
    {
        RequireAdmin(admin);
        await using var db = await contextFactory.CreateDbContextAsync();
        var referrer = await db.Referrers.Include(r => r.User).SingleOrDefaultAsync(r => r.UserId == referrerUserId)
                       ?? throw ReferrerNotFound();

        var key = NewKey();
        referrer.SetupKeyHash = HashKey(key);
        await db.SaveChangesAsync();
        await AuditAsync(admin, "referrer.key", referrer.UserId, referrer.User.Email);
        return new ReferrerKey(referrer.UserId, referrer.User.FullName, referrer.User.Email ?? "", key);
    }

    // ====================================================== first sign-in

    // Proof that the email and secret key matched, carried to the password step.
    public sealed record SetupTicket(string UserId, string KeyHash);

    public async Task<SetupTicket?> CheckKeyAsync(string email, string key)
    {
        await using var scope = scopes.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByEmailAsync(email.Trim());
        if (user is null || user.IsDisabled || await users.IsLockedOutAsync(user) ||
            !await users.IsInRoleAsync(user, AppRoles.Referrer))
        {
            return null;
        }

        var ticket = new SetupTicket(user.Id, HashKey(key));
        if (await IsCurrentAsync(ticket)) return ticket;

        // Wrong keys count towards lockout, like wrong passwords.
        await users.AccessFailedAsync(user);
        return null;
    }

    // False once the key has been used or replaced.
    public async Task<bool> IsCurrentAsync(SetupTicket ticket)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        return await db.Referrers.AnyAsync(r =>
            r.UserId == ticket.UserId && r.SetupKeyHash == ticket.KeyHash && !r.User.IsDisabled);
    }

    // Sets the referrer's own password and uses up the key. Returns the account,
    // or the reasons the password was refused; neither when the ticket is stale.
    public async Task<(ApplicationUser? User, IReadOnlyList<string> Errors)> SetPasswordAsync(SetupTicket ticket, string password)
    {
        if (!await IsCurrentAsync(ticket)) return (null, []);

        await using var scope = scopes.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByIdAsync(ticket.UserId);
        if (user is null) return (null, []);

        var result = await users.ResetPasswordAsync(user, await users.GeneratePasswordResetTokenAsync(user), password);
        if (!result.Succeeded) return (null, result.Errors.Select(e => e.Description).ToList());

        await using (var db = await contextFactory.CreateDbContextAsync())
        {
            var referrer = await db.Referrers.SingleAsync(r => r.UserId == ticket.UserId);
            referrer.SetupKeyHash = null;
            await db.SaveChangesAsync();
        }

        await users.SetLockoutEndDateAsync(user, null);
        await users.ResetAccessFailedCountAsync(user);
        foreach (var claim in (await users.GetClaimsAsync(user)).Where(c => c.Type == StaffClaims.TempPassword).ToList())
            await users.RemoveClaimAsync(user, claim);

        return (user, []);
    }

    // Applies to payments made from now on.
    public async Task<AdminActionResult> SetShareAsync(ClaimsPrincipal admin, string referrerUserId, SetReferrerShareRequest request)
    {
        RequireAdmin(admin);
        Validate(request);
        await using var db = await contextFactory.CreateDbContextAsync();
        var referrer = await db.Referrers.Include(r => r.User).SingleOrDefaultAsync(r => r.UserId == referrerUserId)
                       ?? throw ReferrerNotFound();

        var old = referrer.SharePercent;
        var percent = Math.Round(request.SharePercent, 2);
        if (old == percent) throw Error(409, "That is already the percentage.");

        referrer.SharePercent = percent;
        await db.SaveChangesAsync();
        await AuditAsync(admin, "referrer.percent", referrer.UserId,
            $"{referrer.User.Email}: {old:0.##}% → {percent:0.##}%");
        return Done($"{Name(referrer.User)} now earns {percent:0.##}% of the ClassBridge fee on new payments.");
    }

    public async Task<AdminActionResult> AddTeacherAsync(ClaimsPrincipal admin, string referrerUserId, string teacherUserId)
    {
        RequireAdmin(admin);
        await using var db = await contextFactory.CreateDbContextAsync();
        var referrer = await db.Referrers.Include(r => r.User).SingleOrDefaultAsync(r => r.UserId == referrerUserId)
                       ?? throw ReferrerNotFound();

        var teacher = await (
            from u in db.Users
            join ur in db.UserRoles on u.Id equals ur.UserId
            join r in db.Roles on ur.RoleId equals r.Id
            where u.Id == teacherUserId && r.Name == AppRoles.Teacher
            select u).FirstOrDefaultAsync() ?? throw Error(404, "Choose a teacher account.");

        if (await db.ReferredTeachers.AnyAsync(t => t.TeacherUserId == teacher.Id))
            throw Error(409, "This teacher already has a referrer.");

        db.ReferredTeachers.Add(new ReferredTeacher { TeacherUserId = teacher.Id, ReferrerUserId = referrer.UserId });
        await db.SaveChangesAsync();
        await AuditAsync(admin, "referrer.teacher-add", referrer.UserId, $"{referrer.User.Email}: {teacher.Email}");
        return Done($"{Name(teacher)} now counts for {Name(referrer.User)}.");
    }

    // Money already earned stays; only new payments stop counting.
    public async Task<AdminActionResult> RemoveTeacherAsync(ClaimsPrincipal admin, string referrerUserId, string teacherUserId)
    {
        RequireAdmin(admin);
        await using var db = await contextFactory.CreateDbContextAsync();
        var link = await db.ReferredTeachers.Include(t => t.TeacherUser)
                       .SingleOrDefaultAsync(t => t.TeacherUserId == teacherUserId && t.ReferrerUserId == referrerUserId)
                   ?? throw Error(404, "This teacher is not on this referrer's list.");

        db.ReferredTeachers.Remove(link);
        await db.SaveChangesAsync();
        await AuditAsync(admin, "referrer.teacher-remove", referrerUserId, link.TeacherUser.Email);
        return Done($"{Name(link.TeacherUser)} was removed. Earnings so far are kept.");
    }

    public async Task<AdminActionResult> RecordPayoutAsync(ClaimsPrincipal admin, RecordReferralPayoutRequest request)
    {
        var adminId = RequireAdmin(admin);
        Validate(request);
        var amount = Math.Round(request.AmountEgp, 2);

        await using var db = await contextFactory.CreateDbContextAsync();

        // Serializable, so two admins cannot both pay out the same balance.
        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable)
            : null;

        var referrer = await db.Referrers.Include(r => r.User)
                           .SingleOrDefaultAsync(r => r.UserId == request.ReferrerUserId)
                       ?? throw ReferrerNotFound();
        if (referrer.WithdrawalMethod is null)
            throw Error(400, "This referrer has not connected a withdrawal method yet.");

        var earned = await Paid(db).Where(p => p.ReferrerUserId == referrer.UserId)
            .SumAsync(p => (decimal?)p.ReferralShareEgp) ?? 0m;
        var sent = await db.ReferralPayouts.Where(p => p.ReferrerUserId == referrer.UserId)
            .SumAsync(p => (decimal?)p.AmountEgp) ?? 0m;
        var due = Math.Max(0m, earned - sent);
        if (amount > due) throw Error(400, $"Only {due:N2} EGP is due to this referrer.");

        db.ReferralPayouts.Add(new ReferralPayout
        {
            ReferrerUserId = referrer.UserId,
            AmountEgp = amount,
            Method = referrer.WithdrawalMethod,
            Reference = string.IsNullOrWhiteSpace(request.Reference) ? null : request.Reference.Trim(),
            Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
            PaidByUserId = adminId
        });

        // Money sent counts against what the referrer asked for.
        if (referrer.WithdrawalRequestedEgp is { } asked)
        {
            referrer.WithdrawalRequestedEgp = asked > amount ? asked - amount : null;
            if (referrer.WithdrawalRequestedEgp is null) referrer.WithdrawalRequestedAtUtc = null;
        }

        await db.SaveChangesAsync();
        if (transaction is not null) await transaction.CommitAsync();

        await AuditAsync(admin, "referrer.payout", referrer.UserId,
            $"{referrer.User.Email}: {amount.ToString("N2", CultureInfo.InvariantCulture)} EGP");
        return Done($"Recorded a payout of {amount:N2} EGP to {Name(referrer.User)}.");
    }

    // ================================================================ referrer

    public async Task<ReferrerSummary> GetMineAsync(ClaimsPrincipal user)
    {
        var id = RequireReferrer(user);
        await using var db = await contextFactory.CreateDbContextAsync();
        return (await SummariesAsync(db, id, forAdmin: false)).SingleOrDefault() ?? throw ReferrerNotFound();
    }

    public async Task<AdminActionResult> SaveWithdrawalAsync(ClaimsPrincipal user, SaveWithdrawalRequest request)
    {
        var id = RequireReferrer(user);
        Validate(request);

        var holder = request.HolderName.Trim();
        var account = request.Account.Trim();
        var bank = string.IsNullOrWhiteSpace(request.BankName) ? null : request.BankName.Trim();
        var compact = account.Replace(" ", "").Replace("-", "");

        switch (request.Method)
        {
            case WithdrawalMethods.Wallet:
                if (!EgyptianMobile().IsMatch(compact))
                    throw Error(400, "Enter an Egyptian mobile number, for example 01012345678.");
                (account, bank) = (compact, null);
                break;
            case WithdrawalMethods.InstaPay:
                if (!EgyptianMobile().IsMatch(compact) && !InstaPayAddress().IsMatch(account))
                    throw Error(400, "Enter an InstaPay address (name@instapay) or the mobile number linked to it.");
                if (EgyptianMobile().IsMatch(compact)) account = compact;
                bank = null;
                break;
            case WithdrawalMethods.Bank:
                if (bank is null) throw Error(400, "Enter the bank's name.");
                if (!BankAccount().IsMatch(compact))
                    throw Error(400, "Enter the account number or IBAN (8 to 34 letters and digits).");
                account = compact.ToUpperInvariant();
                break;
            default:
                throw Error(400, "Choose InstaPay, mobile wallet or bank account.");
        }

        await using var db = await contextFactory.CreateDbContextAsync();
        var referrer = await db.Referrers.SingleOrDefaultAsync(r => r.UserId == id) ?? throw ReferrerNotFound();
        referrer.WithdrawalMethod = request.Method;
        referrer.WithdrawalDetailsProtected = Protector.Protect(JsonSerializer.Serialize(new Details(holder, account, bank)));
        referrer.WithdrawalUpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();

        return Done("Your withdrawal method is saved.");
    }

    // Asks for the whole waiting balance; an admin sends it and records it.
    public async Task<AdminActionResult> RequestWithdrawalAsync(ClaimsPrincipal user)
    {
        var id = RequireReferrer(user);
        await using var db = await contextFactory.CreateDbContextAsync();

        // Serializable, so a payout recorded at the same moment is not missed.
        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable)
            : null;

        var referrer = await db.Referrers.SingleOrDefaultAsync(r => r.UserId == id) ?? throw ReferrerNotFound();
        if (referrer.WithdrawalMethod is null) throw Error(400, "Connect a withdrawal method first.");
        if (referrer.WithdrawalRequestedEgp is not null) throw Error(409, "A withdrawal is already waiting to be sent.");

        var earned = await Paid(db).Where(p => p.ReferrerUserId == id).SumAsync(p => (decimal?)p.ReferralShareEgp) ?? 0m;
        var sent = await db.ReferralPayouts.Where(p => p.ReferrerUserId == id).SumAsync(p => (decimal?)p.AmountEgp) ?? 0m;
        var due = earned - sent;
        if (due < WithdrawalRules.MinimumEgp)
            throw Error(400, $"You can withdraw once {WithdrawalRules.MinimumEgp:N2} EGP is waiting.");

        referrer.WithdrawalRequestedEgp = due;
        referrer.WithdrawalRequestedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();
        if (transaction is not null) await transaction.CommitAsync();

        return Done($"You asked to withdraw {due:N2} EGP. ClassBridge will send it to your withdrawal method.");
    }

    // ================================================================= helpers

    private static IQueryable<GroupPayment> Paid(ApplicationDbContext db) =>
        db.GroupPayments.AsNoTracking().Where(p => p.Status == GroupPaymentStatus.Paid);

    private async Task<List<ReferrerSummary>> SummariesAsync(ApplicationDbContext db, string? onlyId, bool forAdmin)
    {
        var profiles = await db.Referrers.AsNoTracking()
            .Where(r => onlyId == null || r.UserId == onlyId)
            .Include(r => r.User)
            .OrderByDescending(r => r.CreatedAtUtc)
            .ToListAsync();

        var earnings = await Paid(db)
            .Where(p => p.ReferrerUserId != null && (onlyId == null || p.ReferrerUserId == onlyId))
            .GroupBy(p => new { ReferrerId = p.ReferrerUserId!, TeacherId = p.Group.Workspace.OwnerUserId })
            .Select(g => new
            {
                g.Key.ReferrerId,
                g.Key.TeacherId,
                Count = g.Count(),
                Teacher = g.Sum(p => p.AmountEgp - p.PlatformFeeEgp),
                Share = g.Sum(p => p.ReferralShareEgp)
            })
            .ToListAsync();

        var links = await db.ReferredTeachers.AsNoTracking()
            .Where(t => onlyId == null || t.ReferrerUserId == onlyId)
            .ToListAsync();

        var payouts = await db.ReferralPayouts.AsNoTracking()
            .Where(p => onlyId == null || p.ReferrerUserId == onlyId)
            .OrderByDescending(p => p.Id)
            .ToListAsync();

        var teacherIds = links.Select(l => l.TeacherUserId).Union(earnings.Select(e => e.TeacherId)).ToList();
        var teachers = await db.Users.AsNoTracking().Where(u => teacherIds.Contains(u.Id))
            .Select(u => new { u.Id, u.FullName, u.Email })
            .ToDictionaryAsync(u => u.Id);

        return profiles.Select(profile =>
        {
            var mineLinks = links.Where(l => l.ReferrerUserId == profile.UserId).ToDictionary(l => l.TeacherUserId);
            var mineEarnings = earnings.Where(e => e.ReferrerId == profile.UserId).ToDictionary(e => e.TeacherId);
            var mineSent = payouts.Where(p => p.ReferrerUserId == profile.UserId).ToList();
            var earned = mineEarnings.Values.Sum(e => e.Share);
            var sent = mineSent.Sum(p => p.AmountEgp);

            return new ReferrerSummary
            {
                UserId = profile.UserId,
                Name = Name(profile.User),
                Email = profile.User.Email,
                IsDisabled = profile.User.IsDisabled,
                HasUnusedKey = forAdmin && profile.SetupKeyHash is not null,
                SharePercent = profile.SharePercent,
                EarnedEgp = earned,
                PaidOutEgp = sent,
                DueEgp = Math.Max(0m, earned - sent),
                RequestedEgp = profile.WithdrawalRequestedEgp,
                RequestedAtUtc = profile.WithdrawalRequestedAtUtc is { } asked
                    ? DateTime.SpecifyKind(asked, DateTimeKind.Utc) : null,
                Withdrawal = Read(profile, forAdmin),
                Teachers = mineLinks.Keys.Union(mineEarnings.Keys).Where(teachers.ContainsKey).Select(id =>
                {
                    var t = teachers[id];
                    var e = mineEarnings.GetValueOrDefault(id);
                    return new ReferredTeacherItem
                    {
                        TeacherUserId = id,
                        Name = string.IsNullOrWhiteSpace(t.FullName) ? "Teacher" : t.FullName,
                        Email = forAdmin ? t.Email : null,
                        LinkedAtUtc = mineLinks.TryGetValue(id, out var link)
                            ? DateTime.SpecifyKind(link.LinkedAtUtc, DateTimeKind.Utc) : null,
                        Payments = e?.Count ?? 0,
                        TeacherEarnedEgp = e?.Teacher ?? 0m,
                        ShareEgp = e?.Share ?? 0m
                    };
                }).OrderByDescending(t => t.ShareEgp).ThenBy(t => t.Name).ToList(),
                Payouts = mineSent.Take(100).Select(p => new ReferralPayoutItem
                {
                    Id = p.Id,
                    AmountEgp = p.AmountEgp,
                    Method = p.Method,
                    Reference = p.Reference,
                    Note = p.Note,
                    PaidAtUtc = DateTime.SpecifyKind(p.PaidAtUtc, DateTimeKind.Utc)
                }).ToList()
            };
        }).ToList();
    }

    // Admins get the full account to send money to; the referrer only its end.
    private WithdrawalInfo? Read(ReferrerProfile profile, bool full)
    {
        if (profile.WithdrawalMethod is null || profile.WithdrawalDetailsProtected is null) return null;
        try
        {
            var details = JsonSerializer.Deserialize<Details>(Protector.Unprotect(profile.WithdrawalDetailsProtected))!;
            return new WithdrawalInfo
            {
                Method = profile.WithdrawalMethod,
                HolderName = details.Holder,
                Account = full ? details.Account
                    : "•••• " + details.Account[^Math.Min(4, details.Account.Length)..],
                BankName = details.Bank,
                UpdatedAtUtc = profile.WithdrawalUpdatedAtUtc is { } at
                    ? DateTime.SpecifyKind(at, DateTimeKind.Utc) : null
            };
        }
        catch (Exception exception) when (exception is CryptographicException or JsonException)
        {
            logger.LogError(exception, "Withdrawal details for a referrer cannot be read.");
            return null;
        }
    }

    private async Task AuditAsync(ClaimsPrincipal admin, string action, string referrerUserId, string? details)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        var email = admin.FindFirstValue(ClaimTypes.Email) ?? admin.Identity?.Name;
        db.AdminAuditEntries.Add(new AdminAuditEntry
        {
            ActorUserId = admin.FindFirstValue(ClaimTypes.NameIdentifier)!,
            ActorEmail = email is { Length: > 256 } ? email[..256] : email,
            Action = action,
            TargetType = "User",
            TargetId = referrerUserId,
            Details = details is { Length: > 500 } ? details[..500] : details
        });
        await db.SaveChangesAsync();
    }

    private static string RequireAdmin(ClaimsPrincipal user) =>
        Require(user, AppRoles.Admin, "Only platform admins can do this.");

    private static string RequireReferrer(ClaimsPrincipal user) =>
        Require(user, AppRoles.Referrer, "Only referring accounts can do this.");

    private static string Require(ClaimsPrincipal user, string role, string refusal)
    {
        var id = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (user.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(id))
            throw Error(401, "Your session has expired. Please sign in again.");
        if (!user.IsInRole(role)) throw Error(403, refusal);
        return id;
    }

    private static void Validate(object request)
    {
        var results = new List<ValidationResult>();
        if (!Validator.TryValidateObject(request, new ValidationContext(request), results, true))
            throw Error(400, string.Join(" ", results.Select(r => r.ErrorMessage)));
    }

    private static void Check(IdentityResult result)
    {
        if (!result.Succeeded) throw Error(400, string.Join(" ", result.Errors.Select(e => e.Description)));
    }

    // Four groups of five, without look-alike characters: far too many to guess.
    private static string NewKey()
    {
        const string letters = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
        return string.Join('-', Enumerable.Range(0, 4).Select(_ => new string(Enumerable.Range(0, 5)
            .Select(_ => letters[RandomNumberGenerator.GetInt32(letters.Length)]).ToArray())));
    }

    // Capitals, dashes and spaces don't matter when the key is typed back.
    private static string HashKey(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        new string(key.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray()))));

    private static string Name(ApplicationUser user) =>
        string.IsNullOrWhiteSpace(user.FullName) ? user.Email ?? "The account" : user.FullName;

    private static AdminActionResult Done(string message) => new() { Message = message };
    private static AdminOperationException Error(int status, string message) => new(status, message);
    private static AdminOperationException ReferrerNotFound() => Error(404, "The referring account could not be found.");

    [GeneratedRegex(@"^01[0125]\d{8}$")]
    private static partial Regex EgyptianMobile();

    [GeneratedRegex(@"^[A-Za-z0-9._-]{3,60}@[A-Za-z]{3,30}$")]
    private static partial Regex InstaPayAddress();

    [GeneratedRegex(@"^[A-Za-z0-9]{8,34}$")]
    private static partial Regex BankAccount();
}
