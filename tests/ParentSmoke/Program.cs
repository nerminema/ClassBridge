using System.Security.Claims;
using System.Reflection;
using ClassBridge.Client.Contracts;
using ParentDashboard = ClassBridge.Client.Pages.ParentDashboard;
using ClassBridge.Client.Services;
using ClassBridge.Data;
using ClassBridge.Models;
using ClassBridge.Services;
using ClassBridge.Services.Payments;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

static void Check(bool valid, string name)
{
    if (!valid) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}

static ClaimsPrincipal Account(string id, string role = "Parent") => new(new ClaimsIdentity([
    new Claim(ClaimTypes.NameIdentifier, id), new Claim(ClaimTypes.Role, role)], "Test"));

var services = new ServiceCollection().AddLogging();
services.AddDbContextFactory<ApplicationDbContext>(o => o.UseInMemoryDatabase("family"));
var gateway = DispatchProxy.Create<IParentGateway, FamilyFake>();
var fake = (FamilyFake)gateway;
var nav = new TestNavigation();
services.AddSingleton(gateway);
var attendance = DispatchProxy.Create<IAttendanceGateway, AttendanceFake>();
services.AddSingleton(attendance);
var work = DispatchProxy.Create<IStudentWorkGateway, StudentFake>();
services.AddSingleton(work);
services.AddSingleton<NavigationManager>(nav);
await using var provider = services.BuildServiceProvider();
var factory = provider.GetRequiredService<IDbContextFactory<ApplicationDbContext>>();
var service = new StudentProgressService(factory);
await using var db = factory.CreateDbContext();
db.Users.AddRange(new ApplicationUser { Id = "a" }, new ApplicationUser { Id = "b" });
db.Workspaces.Add(new Workspace { Id = 1, Name = "School", OwnerUserId = "staff" });
for (int i = 1; i <= 4; i++)
{
    db.Users.Add(new ApplicationUser { Id = $"child{i}", ParentUserId = i == 4 ? "b" : "a",
        ParentLinkStatus = i == 3 ? ParentLinks.Pending : ParentLinks.Confirmed });
    db.Students.Add(new Student { Id = i, WorkspaceId = 1, UserId = $"child{i}", FullName = $"Child {i}" });
}
var now = DateTime.UtcNow;
db.Assignments.Add(new Assignment { Id = 1, WorkspaceId = 1, Title = "Science", MaxScore = 10,
    IsPublished = true, DueAtUtc = now.AddDays(1) });
db.HomeworkSubmissions.AddRange(
    new HomeworkSubmission { WorkspaceId = 1, AssignmentId = 1, StudentId = 1,
        SubmittedAtUtc = now, PublishedAtUtc = now, Score = 8, TeacherFeedback = "Well done" },
    new HomeworkSubmission { WorkspaceId = 1, AssignmentId = 1, StudentId = 2,
        SubmittedAtUtc = now, Score = 3, TeacherFeedback = "Private draft" });
for (int id = 1; id <= 4; id++)
{
    db.ClassSessions.Add(new ClassSession { Id = id, WorkspaceId = 1, Title = $"Session {id}", StartsAtUtc = now,
        Status = id == 4 ? SessionStatus.Cancelled : SessionStatus.Scheduled });
    db.AttendanceRecords.Add(new AttendanceRecord { SessionId = id, WorkspaceId = 1, StudentId = 1,
        Status = id == 1 ? AttendanceStatus.Absent : AttendanceStatus.Present });
}
await db.SaveChangesAsync();
fake.Rows = await service.GetFamilyAsync(Account("a"));
Check(fake.Rows.Count == 2 && fake.Rows.All(c => c.ProfileId < 3), "Only confirmed children of this parent");
Check((await service.GetFamilyAsync(Account("b"))).Single().ProfileId == 4, "Independent families");
Check(fake.Rows[0].Sessions.Count == 3 && fake.Rows[1].Sessions.Count == 0, "Attendance isolation and cancellations");
Check(fake.Rows[0].Progress.Groups.Single().Grades.Single().Score == 8, "Published result");
Check(fake.Rows[1].Progress.Groups.Single().Grades.Count == 0 &&
      fake.Rows[1].Progress.Homework.Single().Score == null, "Unpublished grades hidden");
try { await service.GetFamilyAsync(Account("a", "Student")); throw new Exception("Role check missing"); }
catch (UnauthorizedAccessException) { Console.WriteLine("PASS Parent role required"); }

async Task<string> StudentPage(StudentProgressResponse progress)
{
    ((StudentFake)work).Progress = progress;
    await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
    return await renderer.Dispatcher.InvokeAsync(async () =>
        (await renderer.RenderComponentAsync<ClassBridge.Client.Pages.StudentDashboard>()).ToHtmlString());
}

var student = await StudentPage(fake.Rows[0].Progress);
Check(student.Contains("Science") && student.Contains("80%") && student.Contains("66.7%") && student.Contains("below 85%"),
    "Student dashboard shows published grade and low attendance");
var other = await StudentPage(fake.Rows[1].Progress);
Check(!other.Contains("Private draft") && !other.Contains("30%") && other.Contains("/attendance/summary"),
    "Student dashboard excludes unpublished feedback and scores");

async Task<string> Render(string path)
{
    nav.Go(path);
    await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
    return await renderer.Dispatcher.InvokeAsync(async () =>
        (await renderer.RenderComponentAsync<ParentDashboard>()).ToHtmlString());
}

foreach (var page in new[] { "dashboard", "children", "attendance", "reports" })
{
    var html = await Render(page);
    Check(html.Contains("Child 1") && html.Contains("Child 2") && html.Contains("66.7%") &&
        html.Contains("below 85%") && !html.Contains("Child 3") && !html.Contains("Private draft"), page);
}
// Payments: a parent sees and pays only for their own confirmed children.
db.Groups.AddRange(
    new Group { Id = 1, WorkspaceId = 1, OwnerUserId = "staff", Name = "Maths", JoinFeeEgp = 300, RenewalDay = 1, JoinToken = "t1" },
    new Group { Id = 2, WorkspaceId = 1, OwnerUserId = "staff", Name = "Physics", JoinFeeEgp = 60, RenewalDay = 1,
        BillingInterval = BillingInterval.PerLesson, JoinToken = "t2" });
db.GroupMembers.AddRange(
    new GroupMember { GroupId = 1, UserId = "child1", Role = GroupRole.Student, Status = GroupMemberStatus.Active, PaidUntilUtc = now.AddDays(-1) },
    new GroupMember { GroupId = 2, UserId = "child1", Role = GroupRole.Student, Status = GroupMemberStatus.Active, PaidUntilUtc = BillingCycle.Forever },
    new GroupMember { GroupId = 1, UserId = "child3", Role = GroupRole.Student, Status = GroupMemberStatus.Active, PaidUntilUtc = now.AddDays(-1) },
    new GroupMember { GroupId = 1, UserId = "child4", Role = GroupRole.Student, Status = GroupMemberStatus.Active, PaidUntilUtc = now.AddDays(-1) });
db.Lessons.AddRange(
    new Lesson { Id = 1, WorkspaceId = 1, GroupId = 1, Title = "Exam revision", PriceEgp = 75 },
    new Lesson { Id = 2, WorkspaceId = 1, GroupId = 2, Title = "Optics" },
    new Lesson { Id = 3, WorkspaceId = 1, GroupId = 2, Title = "Free intro", PriceEgp = 0 });
db.GroupPayments.AddRange(
    new GroupPayment { GroupId = 1, StudentUserId = "child1", Kind = GroupPaymentKind.Join, Status = GroupPaymentStatus.Paid, AmountEgp = 300, CreatedAtUtc = now.AddDays(-30) },
    new GroupPayment { GroupId = 1, StudentUserId = "child1", Kind = GroupPaymentKind.Renewal, Status = GroupPaymentStatus.Failed, AmountEgp = 300, CreatedAtUtc = now.AddDays(-2) },
    new GroupPayment { GroupId = 1, StudentUserId = "child4", Kind = GroupPaymentKind.Join, Status = GroupPaymentStatus.Paid, AmountEgp = 999, CreatedAtUtc = now.AddDays(-30) });
await db.SaveChangesAsync();

var gatewayFake = new PaymentFake();
var pay = new FamilyPaymentService(new GroupJoinService(factory, gatewayFake));
async Task<FamilyPayments> Child1() => (await service.GetFamilyAsync(Account("a"))).Single(c => c.ProfileId == 1).Payments;
async Task Refused(Func<Task> action, int status, string name)
{
    var charges = gatewayFake.Requests.Count;
    try { await action(); }
    catch (ParentOperationException e) { Check(e.StatusCode == status && gatewayFake.Requests.Count == charges, name); return; }
    throw new Exception(name);
}

var money = await Child1();
Check(money.TotalPaidEgp == 300 && money.DueNowEgp == 300 && money.History.Count == 2, "Totals count paid payments only");
Check(money.History.All(p => p.PaidBy == "Child 1"), "Older payments shown as the child's own");
Check(money.Lessons.Single(l => l.LessonId == 2).CanPay && !money.Lessons.Single(l => l.LessonId == 1).CanPay &&
    money.Lessons.Count == 2, "Paid lessons listed, locked behind an ended subscription, free ones left out");

await Refused(() => pay.PayGroupAsync(Account("b"), 1, 1), 404, "Another family's child refused");
await Refused(() => pay.PayGroupAsync(Account("a"), 3, 1), 404, "Pending link refused");
await Refused(() => pay.PayGroupAsync(Account("a"), 2, 1), 404, "Child outside the group refused");
await Refused(() => pay.PayGroupAsync(Account("a", "Student"), 1, 1), 401, "Only parents pay for a child");
await Refused(() => pay.PayLessonAsync(Account("b"), 1, 2), 404, "Another family's lesson refused");
await Refused(() => pay.PayLessonAsync(Account("a"), 1, 1), 400, "Lesson refused until the group is renewed");

fake.Rows = await service.GetFamilyAsync(Account("a"));
var paymentsPage = await Render("payments");
Check(paymentsPage.Contains("Pay 300 EGP") && paymentsPage.Contains("Pay 60 EGP") && paymentsPage.Contains("Exam revision") &&
    paymentsPage.Contains("Payment history") && !paymentsPage.Contains("999"), "Payments page");
Check((await Render("dashboard")).Contains("300 EGP paid so far"), "Payments on the dashboard");

var renewal = await pay.PayGroupAsync(Account("a"), 1, 1);
Check(renewal.AmountEgp == 300 && gatewayFake.Requests.Single().UserId == "a", "Parent is charged for the renewal");
await pay.PayLessonAsync(Account("a"), 1, 1);
money = await Child1();
Check(money.TotalPaidEgp == 675 && money.DueNowEgp == 0 && !money.Subscriptions.Single(s => s.GroupId == 1).IsLapsed &&
    money.History.Count(p => p.PaidBy == "You") == 2 && money.Lessons.Single().LessonId == 2, "Renewal and lesson recorded for the child");
await Refused(() => pay.PayGroupAsync(Account("a"), 1, 1), 400, "Double renewal refused");
await Refused(() => pay.PayLessonAsync(Account("a"), 1, 1), 400, "Double lesson payment refused");

gatewayFake.Decline = true;
try { await pay.PayLessonAsync(Account("a"), 1, 2); throw new Exception("Declined payment accepted"); }
catch (ParentOperationException e) { Check(e.Message == "Card declined" && (await Child1()).TotalPaidEgp == 675, "Declined payment not counted"); }

(await db.Users.FindAsync("child1"))!.ParentLinkStatus = ParentLinks.Declined;
await db.SaveChangesAsync();
fake.Rows = await service.GetFamilyAsync(Account("a"));
Check(fake.Rows.Single().ProfileId == 2, "Removed child excluded after refresh");
await Refused(() => pay.PayLessonAsync(Account("a"), 1, 2), 404, "Removed child can no longer be paid for");

// Self-registered children: accepted by the parent, but no student profile yet.
db.Users.AddRange(
    new ApplicationUser { Id = "c" },
    new ApplicationUser { Id = "new1", FullName = "New One", ParentUserId = "c", ParentLinkStatus = ParentLinks.Confirmed, CreatedAtUtc = now },
    new ApplicationUser { Id = "new2", FullName = "New Two", ParentUserId = "c", ParentLinkStatus = ParentLinks.Confirmed, CreatedAtUtc = now.AddMinutes(1) },
    new ApplicationUser { Id = "new3", FullName = "Still Pending", ParentUserId = "c", ParentLinkStatus = ParentLinks.Pending, CreatedAtUtc = now });
await db.SaveChangesAsync();
fake.Rows = await service.GetFamilyAsync(Account("c"));
Check(fake.Rows.Select(c => c.Name).SequenceEqual(["New One", "New Two"]) &&
      fake.Rows.Select(c => c.ProfileId).SequenceEqual([-1, -2]), "Confirmed children without a profile are listed, pending are not");
foreach (var page in new[] { "dashboard", "children", "attendance", "reports" })
{
    var html = await Render(page);
    Check(html.Contains("Not in a group yet") && html.Contains("New Two") && !html.Contains("No confirmed links") &&
        !html.Contains("#-1") && !html.Contains("No homework to show"), "No profile: " + page);
}
db.Students.Add(new Student { Id = 9, WorkspaceId = 1, UserId = "new2", FullName = "New Two" });
await db.SaveChangesAsync();
fake.Rows = await service.GetFamilyAsync(Account("c"));
Check(fake.Rows.Select(c => c.ProfileId).SequenceEqual([9, -1]), "Child with a profile shows real progress, the other stays listed");
fake.Rows = [];
Check((await Render("dashboard")).Contains("No confirmed links"), "Empty family");

async Task<string> AssistantPage()
{
    await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
    return await renderer.Dispatcher.InvokeAsync(async () =>
        (await renderer.RenderComponentAsync<ClassBridge.Client.Pages.AssistantDashboard>()).ToHtmlString());
}

Check((await AssistantPage()).Contains("No active groups"), "Assistant without groups");
((AttendanceFake)attendance).Groups = [new() { Id = 7, Name = "Science" }];
var dashboard = await AssistantPage();
Check(dashboard.Contains("/attendance/41") && !dashboard.Contains("/attendance/42") &&
    !dashboard.Contains("/attendance/43"), "Only active sessions for selected group");
Check(dashboard.Contains("Needs follow-up") && !dashboard.Contains("Too early") &&
    !dashboard.Contains("At threshold"), "Attendance alert threshold and minimum sample");

public class StudentFake : DispatchProxy
{
    public StudentProgressResponse Progress { get; set; } = null!;
    protected override object Invoke(MethodInfo? method, object?[]? args) =>
        method?.Name == nameof(IStudentWorkGateway.GetProgressAsync)
            ? Task.FromResult(Progress) : throw new NotSupportedException();
}

public class AttendanceFake : DispatchProxy
{
    public List<GroupOption> Groups { get; set; } = [];
    protected override object Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
    {
        nameof(IAttendanceGateway.GetGroupsAsync) => Task.FromResult(Groups),
        nameof(IAttendanceGateway.GetSessionsAsync) when args![2] is 7 =>
            Task.FromResult(new List<AttendanceSessionItem>
            {
                new() { SessionId = 41, GroupId = 7, StartsAtUtc = DateTime.UtcNow },
                new() { SessionId = 42, GroupId = 7, IsCancelled = true },
                new() { SessionId = 43, GroupId = 8 }
            }),
        nameof(IAttendanceGateway.GetSummaryAsync) when args![0] is null =>
            Task.FromResult(new AttendanceSummaryResponse { Rows = [
                new() { Present = 2, Absent = 1 }
            ] }),
        nameof(IAttendanceGateway.GetSummaryAsync) when args![0] is 7 =>
            Task.FromResult(new AttendanceSummaryResponse { Rows = [
                new() { StudentName = "Needs follow-up", Absent = 3, Percent = 0 },
                new() { StudentName = "Too early", Absent = 2, Percent = 0 },
                new() { StudentName = "At threshold", Present = 17, Absent = 3, Percent = 85 }
            ] }),
        _ => throw new NotSupportedException()
    };
}

public class FamilyFake : DispatchProxy
{
    public List<FamilyChild> Rows { get; set; } = [];
    protected override object Invoke(MethodInfo? method, object?[]? args) =>
        method?.Name == nameof(IParentGateway.GetFamilyAsync) ? Task.FromResult(Rows) : throw new NotSupportedException();
}

sealed class PaymentFake : IPaymentGateway
{
    public List<PaymentRequest> Requests { get; } = [];
    public bool Decline { get; set; }
    public Task<PaymentOutcome> ChargeAsync(PaymentRequest request, CancellationToken cancellationToken = default)
    {
        Requests.Add(request);
        return Task.FromResult(Decline ? new PaymentOutcome(false, null, "Card declined") : new PaymentOutcome(true, "REF", null));
    }
}

sealed class TestNavigation: NavigationManager
{
    public TestNavigation() => Initialize("https://localhost/", "https://localhost/parent/dashboard");
    public void Go(string path) => Uri = BaseUri + "parent/" + path;
}
