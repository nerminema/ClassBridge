// The top search bar: each role finds only what it may open.
// Runs in memory, or against SQL Server when given a connection string for a
// throwaway database (it is deleted and created again).
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using ClassBridge.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

static void Check(bool valid, string name)
{
    if (!valid) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}

static ClaimsPrincipal Account(string id, string role) => new(new ClaimsIdentity([
    new Claim(ClaimTypes.NameIdentifier, id), new Claim(ClaimTypes.Role, role)], "Test"));

var services = new ServiceCollection().AddLogging();
if (args.Length > 0) services.AddDbContextFactory<ApplicationDbContext>(o => o.UseSqlServer(args[0]));
else services.AddDbContextFactory<ApplicationDbContext>(o => o.UseInMemoryDatabase("search"));
services.AddScoped(sp => sp.GetRequiredService<IDbContextFactory<ApplicationDbContext>>().CreateDbContext());
services.AddIdentityCore<ApplicationUser>().AddRoles<IdentityRole>().AddEntityFrameworkStores<ApplicationDbContext>();
services.AddScoped<SiteSearchService>();
await using var provider = services.BuildServiceProvider();
await using var scope = provider.CreateAsyncScope();
var factory = provider.GetRequiredService<IDbContextFactory<ApplicationDbContext>>();
var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
var search = scope.ServiceProvider.GetRequiredService<SiteSearchService>();

await using var db = factory.CreateDbContext();
if (args.Length > 0) await db.Database.EnsureDeletedAsync();
await db.Database.EnsureCreatedAsync();

foreach (var name in AppRoles.All)
    if (!await roles.RoleExistsAsync(name)) await roles.CreateAsync(new IdentityRole(name));

async Task Person(string id, string fullName, string role, string? parent = null)
{
    var user = new ApplicationUser
    {
        Id = id, UserName = $"{id}@x.test", Email = $"{id}@x.test", FullName = fullName,
        ParentUserId = parent, ParentLinkStatus = parent is null ? ParentLinks.None : ParentLinks.Confirmed
    };
    await users.CreateAsync(user);
    await users.AddToRoleAsync(user, role);
}

await Person("t1", "Zed Teacher One", AppRoles.Teacher);
await Person("t2", "Zed Teacher Two", AppRoles.Teacher);
await Person("p1", "Zed Parent One", AppRoles.Parent);
await Person("a1", "Zed Assistant", AppRoles.Assistant);
await Person("s1", "Zed Student One", AppRoles.Student, "p1");
await Person("s2", "Zed Student Two", AppRoles.Student);

var w1 = new Workspace { Name = "One", OwnerUserId = "t1" };
var w2 = new Workspace { Name = "Two", OwnerUserId = "t2" };
db.Workspaces.AddRange(w1, w2);
await db.SaveChangesAsync();
db.WorkspaceMembers.AddRange(
    new WorkspaceMember { WorkspaceId = w1.Id, UserId = "t1" },
    new WorkspaceMember { WorkspaceId = w2.Id, UserId = "t2" },
    new WorkspaceMember { WorkspaceId = w1.Id, UserId = "a1" },
    new WorkspaceMember { WorkspaceId = w1.Id, UserId = "s1" },
    new WorkspaceMember { WorkspaceId = w2.Id, UserId = "s2" });
await db.SaveChangesAsync();
db.Students.AddRange(
    new Student { WorkspaceId = w1.Id, UserId = "s1", FullName = "Zed Student One", StudentCode = "A1" },
    new Student { WorkspaceId = w2.Id, UserId = "s2", FullName = "Zed Student Two", StudentCode = "B1" });

var mine = new Group { WorkspaceId = w1.Id, OwnerUserId = "t1", Name = "Zed Physics", JoinToken = "a" };
var unpaid = new Group { WorkspaceId = w1.Id, OwnerUserId = "t1", Name = "Zed Maths", JoinToken = "b" };
var other = new Group { WorkspaceId = w2.Id, OwnerUserId = "t2", Name = "Zed Other", JoinToken = "c" };
db.Groups.AddRange(mine, unpaid, other);
await db.SaveChangesAsync();

GroupMember Member(Group group, string userId, GroupRole role, DateTime? paidUntil = null) => new()
{
    GroupId = group.Id, UserId = userId, Role = role, Status = GroupMemberStatus.Active, PaidUntilUtc = paidUntil
};
db.GroupMembers.AddRange(
    Member(mine, "s1", GroupRole.Student, DateTime.UtcNow.AddDays(30)),
    Member(unpaid, "s1", GroupRole.Student, DateTime.UtcNow.AddDays(-1)),
    Member(other, "s2", GroupRole.Student, DateTime.UtcNow.AddDays(30)),
    Member(mine, "a1", GroupRole.Assistant));
db.Lessons.AddRange(
    new Lesson { WorkspaceId = w1.Id, GroupId = mine.Id, Title = "Zed Forces" },
    new Lesson { WorkspaceId = w1.Id, GroupId = unpaid.Id, Title = "Zed Algebra" },
    new Lesson { WorkspaceId = w2.Id, GroupId = other.Id, Title = "Zed Secret" },
    new Lesson { WorkspaceId = w1.Id, GroupId = mine.Id, Title = "Zed Archived", IsArchived = true });
await db.SaveChangesAsync();

async Task<string> Found(ClaimsPrincipal who, string term = "Zed") =>
    string.Join(",", (await search.SearchAsync(who, term)).Select(h => h.Title).Order(StringComparer.Ordinal));

Check(await Found(Account("t1", AppRoles.Teacher)) ==
      "Zed Algebra,Zed Assistant,Zed Forces,Zed Maths,Zed Parent One,Zed Physics,Zed Student One",
      "A teacher finds their own workspace only");
Check(await Found(Account("t2", AppRoles.Teacher)) == "Zed Other,Zed Secret,Zed Student Two",
      "Another teacher finds only theirs");
Check(await Found(Account("a1", AppRoles.Assistant)) == "Zed Forces,Zed Physics,Zed Student One",
      "An assistant finds their groups only");
Check(await Found(Account("s1", AppRoles.Student)) == "Zed Forces,Zed Maths,Zed Physics",
      "A student finds their groups and paid-up lessons, no people");
Check(await Found(Account("p1", AppRoles.Parent)) == "Zed Student One", "A parent finds their child only");
Check(await Found(Account("r1", AppRoles.Referrer)) == "", "A referrer finds nothing");
var everything = await search.SearchAsync(Account("admin", AppRoles.Admin), "Zed");
Check(everything.Count(h => h.Kind == "user") == 5 && everything.Count(h => h.Kind == "group") == 3 &&
      everything.All(h => h.Url.StartsWith("/admin/")), "An admin searches everything, five of each at most");
Check(await Found(Account("t1", AppRoles.Teacher), "Z") == "", "One letter searches nothing");
Check(await Found(new ClaimsPrincipal(new ClaimsIdentity())) == "", "Signed out finds nothing");
Console.WriteLine("All search checks passed.");
