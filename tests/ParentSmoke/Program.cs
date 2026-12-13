using System.Security.Claims;
using System.Reflection;
using ClassBridge.Client.Contracts;
using ParentDashboard = ClassBridge.Client.Pages.ParentDashboard;
using ClassBridge.Client.Services;
using ClassBridge.Data;
using ClassBridge.Models;
using ClassBridge.Services;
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
(await db.Users.FindAsync("child1"))!.ParentLinkStatus = ParentLinks.Declined;
await db.SaveChangesAsync();
fake.Rows = await service.GetFamilyAsync(Account("a"));
Check(fake.Rows.Single().ProfileId == 2, "Removed child excluded after refresh");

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

var settings = new WorkspaceService(factory, new GroupService(factory));
db.WorkspaceMembers.Add(new WorkspaceMember { WorkspaceId = 1, UserId = "staff" });
db.Workspaces.Add(new Workspace { Id = 2, Name = "Other school", OwnerUserId = "owner2" });
db.WorkspaceMembers.Add(new WorkspaceMember { WorkspaceId = 2, UserId = "owner2" });
await db.SaveChangesAsync();
var teacher = Account("staff", "Teacher");
var edit = await settings.GetProfileAsync(teacher);
var stale = await settings.GetProfileAsync(teacher);
edit.Name = "  Alexandria School  ";
edit.ContactEmail = "school@example.org";
edit.LogoPng = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
var saved = await settings.SaveProfileAsync(teacher, edit);
var stored = await settings.GetProfileAsync(teacher);
Check(stored.Name == "Alexandria School" && stored.ContactEmail == edit.ContactEmail &&
    stored.LogoPng!.SequenceEqual(edit.LogoPng), "Workspace profile and logo persist");
async Task Rejected(Func<Task> action, int code, string label)
{
    try { await action(); throw new Exception(label); }
    catch (WorkspaceOperationException ex) when (ex.StatusCode == code) { Check(true, label); }
}
await Rejected(() => settings.GetProfileAsync(Account("staff", "Assistant")), 403, "Assistant cannot read settings");
await Rejected(() => settings.SaveProfileAsync(Account("owner2", "Teacher"), saved), 409, "Cross-workspace update blocked");
await Rejected(() => settings.SaveProfileAsync(teacher, stale), 409, "Stale edit blocked");
saved.LogoPng = [1, 2];
await Rejected(() => settings.SaveProfileAsync(teacher, saved), 400, "Invalid logo blocked");
saved.LogoPng = null;
saved.Name = " ";
await Rejected(() => settings.SaveProfileAsync(teacher, saved), 400, "Blank name blocked");
saved.Name = stored.Name;
await settings.SaveProfileAsync(teacher, saved);
Check((await settings.GetProfileAsync(teacher)).LogoPng == null &&
    await db.WorkspaceAuditEntries.CountAsync(a => a.Action == "workspace.update") == 2,
    "Logo removed and only successful saves audited");

var rules = await settings.GetProfileAsync(teacher);
rules.AttendanceThreshold = 101;
await Rejected(() => settings.SaveProfileAsync(teacher, rules), 400, "Reject out-of-range threshold");
rules.AttendanceThreshold = 60;
rules.TimeZoneId = "Unknown/Nowhere";
await Rejected(() => settings.SaveProfileAsync(teacher, rules), 400, "Reject invalid zone");
rules.TimeZoneId = "Asia/Dubai";
await settings.SaveProfileAsync(teacher, rules);
var reader = new AttendanceService(factory, null!, provider.GetRequiredService<ILogger<AttendanceService>>());
Check(await reader.GetClockAsync(teacher) == new AttendanceClock("Asia/Dubai", 60), "Teacher rules saved");
Check(await reader.GetClockAsync(Account("owner2", "Teacher")) == new AttendanceClock(), "Other school retains default rules");
var learner = Account("child1", "Student");
var attendanceRow = (await reader.GetSummaryAsync(learner, null, null, null)).Rows.Single();
Check(attendanceRow.Threshold == 60 && !attendanceRow.IsLow && attendanceRow.Percent == 66.7m,
    "Student summary uses configured threshold");
Check((await reader.GetClockAsync(learner)).ZoneId == "Asia/Dubai", "Student date filters use school time");
var instant = new DateTime(2026, 12, 13, 21, 0, 0, DateTimeKind.Utc);
var local = WorkspaceTime.ToLocal(instant, "Asia/Dubai");
Check(local.Day == 14 && local.Hour == 1 && WorkspaceTime.ToUtc(local, "Asia/Dubai") == instant &&
    WorkspaceTime.ToLocal(instant).Day == 13, "Local midnight and UTC round trip are isolated");
foreach (var zone in WorkspaceTime.Supported) _ = WorkspaceTime.ToLocal(instant, zone);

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
        nameof(IAttendanceGateway.GetClockAsync) => Task.FromResult(new AttendanceClock()),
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

sealed class TestNavigation : NavigationManager
{
    public TestNavigation() => Initialize("https://localhost/", "https://localhost/parent/dashboard");
    public void Go(string path) => Uri = BaseUri + "parent/" + path;
}
