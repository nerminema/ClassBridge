// Referring accounts: who can do what, and how the money adds up.
// Runs in memory, or against SQL Server when given a connection string for a
// throwaway database (it is deleted and created again).
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using ClassBridge.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

static void Check(bool valid, string name)
{
    if (!valid) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}

static async Task Refused(Func<Task> action, int status, string name)
{
    try { await action(); }
    catch (AdminOperationException e) when (e.StatusCode == status) { Console.WriteLine("PASS " + name); return; }
    throw new Exception(name + " was not refused");
}

static ClaimsPrincipal Account(string id, string role) => new(new ClaimsIdentity([
    new Claim(ClaimTypes.NameIdentifier, id), new Claim(ClaimTypes.Role, role)], "Test"));

var services = new ServiceCollection().AddLogging();
if (args.Length > 0) services.AddDbContextFactory<ApplicationDbContext>(o => o.UseSqlServer(args[0]));
else services.AddDbContextFactory<ApplicationDbContext>(o => o.UseInMemoryDatabase("referrals"));
services.AddScoped(sp => sp.GetRequiredService<IDbContextFactory<ApplicationDbContext>>().CreateDbContext());
services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
services.AddIdentityCore<ApplicationUser>(o => o.User.RequireUniqueEmail = true)
    .AddRoles<IdentityRole>().AddEntityFrameworkStores<ApplicationDbContext>().AddDefaultTokenProviders();
services.AddScoped<ReferralService>();
await using var provider = services.BuildServiceProvider();
await using var scope = provider.CreateAsyncScope();
var factory = provider.GetRequiredService<IDbContextFactory<ApplicationDbContext>>();
var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
var service = scope.ServiceProvider.GetRequiredService<ReferralService>();

await using var db = factory.CreateDbContext();
if (args.Length > 0) await db.Database.EnsureDeletedAsync();
await db.Database.EnsureCreatedAsync();

await roles.CreateAsync(new IdentityRole(AppRoles.Teacher));
foreach (var id in new[] { "t1", "t2", "s1" })
    await users.CreateAsync(new ApplicationUser { Id = id, UserName = $"{id}@x.test", Email = $"{id}@x.test", FullName = id });
await users.AddToRoleAsync((await users.FindByIdAsync("t1"))!, AppRoles.Teacher);
await users.AddToRoleAsync((await users.FindByIdAsync("t2"))!, AppRoles.Teacher);

var w1 = new Workspace { Name = "One", OwnerUserId = "t1" };
var w2 = new Workspace { Name = "Two", OwnerUserId = "t2" };
db.Workspaces.AddRange(w1, w2);
await db.SaveChangesAsync();
var g1 = new Group { WorkspaceId = w1.Id, OwnerUserId = "t1", Name = "A", JoinToken = "a" };
var g2 = new Group { WorkspaceId = w2.Id, OwnerUserId = "t2", Name = "B", JoinToken = "b" };
db.Groups.AddRange(g1, g2);
await db.SaveChangesAsync();

var admin = Account("admin", AppRoles.Admin);
var teacher = Account("t1", AppRoles.Teacher);
var request = new CreateReferrerRequest { FullName = "Ref One", Email = "ref@x.test", SharePercent = 20 };

await Refused(() => service.CreateAsync(teacher, request), 403, "Only admins create referrers");
await Refused(() => service.GetReferrersAsync(teacher), 403, "Only admins see referrers");

var created = await service.CreateAsync(admin, request);
var account = (await users.FindByIdAsync(created.UserId))!;
Check(await users.IsInRoleAsync(account, AppRoles.Referrer) && account.PasswordHash is null, "Account created without a password");
Check(created.SecretKey.Length == 23, "Secret key generated");
await using (var read = factory.CreateDbContext())
    Check((await read.Referrers.SingleAsync()).SetupKeyHash is { Length: 64 } hash && !hash.Contains(created.SecretKey), "Only the key's hash is stored");
await Refused(() => service.CreateAsync(admin, request), 409, "Email used once");

await Refused(() => service.NewKeyAsync(teacher, created.UserId), 403, "Only admins generate keys");
var second = await service.NewKeyAsync(admin, created.UserId);
Check(await service.CheckKeyAsync("ref@x.test", created.SecretKey) is null, "A replaced key stops working");
Check(await service.CheckKeyAsync("t1@x.test", second.SecretKey) is null, "A key only works with its own email");
var ticket = await service.CheckKeyAsync("REF@x.test", " " + second.SecretKey.ToLowerInvariant().Replace("-", "") + " ");
Check(ticket is not null, "Email and key match, however the key is typed");
var weak = await service.SetPasswordAsync(ticket!, "abc");
Check(weak.User is null && weak.Errors.Count > 0 && await service.IsCurrentAsync(ticket!), "A refused password keeps the key");
var set = await service.SetPasswordAsync(ticket!, "Own#Password1");
await using (var fresh = provider.CreateAsyncScope())
{
    var later = fresh.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
    Check(set.User is not null && await later.CheckPasswordAsync((await later.FindByIdAsync(created.UserId))!, "Own#Password1"),
        "Referrer chooses a password");
}
Check(await service.CheckKeyAsync("ref@x.test", second.SecretKey) is null, "A key works once");
Check(await service.SetPasswordAsync(ticket!, "Other#Password2") is { User: null, Errors.Count: 0 }, "A used ticket is stale");
Check((await service.GetReferrersAsync(admin)).Referrers.Single().HasUnusedKey == false, "Admin sees the key was used");

var me = Account(created.UserId, AppRoles.Referrer);
await Refused(() => service.GetReferrersAsync(me), 403, "A referrer is not an admin");
await Refused(() => service.GetMineAsync(teacher), 403, "Teachers have no referral page");

async Task<GroupPayment> Pay(Group group, GroupPaymentStatus status = GroupPaymentStatus.Paid)
{
    await using var context = factory.CreateDbContext();
    var payment = new GroupPayment
    {
        GroupId = group.Id, StudentUserId = "s1", Kind = GroupPaymentKind.Join, Status = status,
        AmountEgp = 1000, PlatformFeeEgp = 100
    };
    await ReferralShare.ApplyAsync(context, payment, group.WorkspaceId);
    context.GroupPayments.Add(payment);
    await context.SaveChangesAsync();
    return payment;
}

Check((await Pay(g1)).ReferralShareEgp == 0, "Nothing before the teacher is added");
await service.AddTeacherAsync(admin, created.UserId, "t1");
await Refused(() => service.AddTeacherAsync(admin, created.UserId, "t1"), 409, "One referrer per teacher");
await Refused(() => service.AddTeacherAsync(admin, created.UserId, "s1"), 404, "Only teachers can be added");

Check((await Pay(g1)).ReferralShareEgp == 20, "20% of the 100 EGP fee");
await Pay(g1, GroupPaymentStatus.Failed);
Check((await Pay(g2)).ReferralShareEgp == 0, "Other teachers do not count");
await service.SetShareAsync(admin, created.UserId, new SetReferrerShareRequest { SharePercent = 50 });
Check((await Pay(g1)).ReferralShareEgp == 50, "A new percentage counts for new payments");

var mine = await service.GetMineAsync(me);
Check(mine.EarnedEgp == 70 && mine.DueEgp == 70, "Earned 20 + 50, failed payment ignored");
Check(mine.Teachers.Single() is { Payments: 2, TeacherEarnedEgp: 1800, ShareEgp: 70, Email: null },
    "Teacher figures, without the teacher's email");

var pay = new RecordReferralPayoutRequest { ReferrerUserId = created.UserId, AmountEgp = 30, Reference = "R1" };
await Refused(() => service.RecordPayoutAsync(admin, pay), 400, "No payout without a withdrawal method");

await Refused(() => service.SaveWithdrawalAsync(teacher,
    new SaveWithdrawalRequest { HolderName = "x", Account = "01012345678" }), 403, "Only the referrer connects a method");
await Refused(() => service.SaveWithdrawalAsync(me,
    new SaveWithdrawalRequest { Method = "wallet", HolderName = "Ref", Account = "12345" }), 400, "Bad wallet number");
await Refused(() => service.SaveWithdrawalAsync(me,
    new SaveWithdrawalRequest { Method = "bank", HolderName = "Ref", Account = "EG380019000500000000263180002" }), 400, "Bank needs a name");
await service.SaveWithdrawalAsync(me, new SaveWithdrawalRequest { Method = "wallet", HolderName = "Ref", Account = "010 1234 5678" });

var masked = (await service.GetMineAsync(me)).Withdrawal!;
var full = (await service.GetReferrersAsync(admin)).Referrers.Single().Withdrawal!;
Check(masked.Account == "•••• 5678" && full.Account == "01012345678", "Referrer sees the end, admin sees all");
await using (var read = factory.CreateDbContext())
    Check(!(await read.Referrers.SingleAsync()).WithdrawalDetailsProtected!.Contains("01012345678"), "Stored encrypted");

await service.RecordPayoutAsync(admin, pay);
await Refused(() => service.RecordPayoutAsync(admin,
    new RecordReferralPayoutRequest { ReferrerUserId = created.UserId, AmountEgp = 41 }), 400, "Never more than is due");
mine = await service.GetMineAsync(me);
Check(mine.PaidOutEgp == 30 && mine.DueEgp == 40 && mine.Payouts.Single().Method == "wallet", "Payout recorded");

// Withdrawals: from 1000 EGP, the whole balance, one request at a time.
await Refused(() => service.RequestWithdrawalAsync(teacher), 403, "Only referrers ask to withdraw");
await Refused(() => service.RequestWithdrawalAsync(me), 400, "No withdrawal below 1000 EGP");
async Task Earn(decimal share)
{
    await using var context = factory.CreateDbContext();
    context.GroupPayments.Add(new GroupPayment
    {
        GroupId = g1.Id, StudentUserId = "s1", Kind = GroupPaymentKind.Join, Status = GroupPaymentStatus.Paid,
        AmountEgp = share * 20, PlatformFeeEgp = share * 2, ReferrerUserId = created.UserId, ReferralShareEgp = share
    });
    await context.SaveChangesAsync();
}
await Earn(959.99m);
await Refused(() => service.RequestWithdrawalAsync(me), 400, "999.99 EGP is still below the minimum");
await Earn(0.01m);
await service.RequestWithdrawalAsync(me);
mine = await service.GetMineAsync(me);
Check(mine.RequestedEgp == 1000 && mine.RequestedAtUtc is not null && mine.DueEgp == 1000, "1000 EGP can be requested");
await Refused(() => service.RequestWithdrawalAsync(me), 409, "One request at a time");
await service.RecordPayoutAsync(admin, new RecordReferralPayoutRequest { ReferrerUserId = created.UserId, AmountEgp = 400 });
Check((await service.GetMineAsync(me)).RequestedEgp == 600, "A part payment leaves the rest requested");
await service.RecordPayoutAsync(admin, new RecordReferralPayoutRequest { ReferrerUserId = created.UserId, AmountEgp = 600 });
mine = await service.GetMineAsync(me);
Check(mine.RequestedEgp is null && mine.RequestedAtUtc is null && mine.DueEgp == 0, "Paying it closes the request");

await service.RemoveTeacherAsync(admin, created.UserId, "t1");
Check((await Pay(g1)).ReferralShareEgp == 0, "Removed teacher stops counting");
mine = await service.GetMineAsync(me);
Check(mine.EarnedEgp == 1030 && mine.Teachers.Single().LinkedAtUtc == null, "Earlier earnings are kept");

await service.AddTeacherAsync(admin, created.UserId, "t2");
account = (await users.FindByIdAsync(created.UserId))!;
await using (var edit = factory.CreateDbContext())
{
    (await edit.Users.SingleAsync(u => u.Id == created.UserId)).IsDisabled = true;
    await edit.SaveChangesAsync();
}
Check((await Pay(g2)).ReferralShareEgp == 0, "A disabled referrer earns nothing new");

var list = await service.GetReferrersAsync(admin);
Check(list.FreeTeachers.Select(t => t.UserId).SequenceEqual(["t1"]), "Only unassigned teachers offered");
await using (var audit = factory.CreateDbContext())
    Check(await audit.AdminAuditEntries.CountAsync() == 9, "Admin changes are audited");

if (args.Length > 0) await db.Database.EnsureDeletedAsync();
Console.WriteLine("All referral checks passed.");
