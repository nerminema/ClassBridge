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
services.AddSingleton(DispatchProxy.Create<IStudentMistakesGateway, MistakesFake>());
services.AddSingleton(DispatchProxy.Create<IStudentAnnouncementsGateway, AnnouncementsFake>());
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

db.Users.Add(new ApplicationUser { Id = "helper", FullName = "Assistant One" });
db.GroupMembers.AddRange(new GroupMember { UserId = "helper", GroupId = 1, Role = GroupRole.Assistant },
    new GroupMember { UserId = "helper", GroupId = 2, Role = GroupRole.Assistant });
db.ClassSessions.Add(new ClassSession { Id = 91, WorkspaceId = 1, GroupId = 1, Title = "Practice",
    StartsAtUtc = now, EndsAtUtc = now.AddHours(1), Status = SessionStatus.Scheduled });
await db.SaveChangesAsync();
var helper = Account("helper", "Assistant");
var assignments = await settings.GetPermissionsAsync(teacher);
var first = assignments.Single(x => x.GroupName == "Maths");
Check(first.Level == AttendanceAccess.Correct && first.ManageStudents, "Existing staff keep access");
var limit = new ChangeAssistantAccess(first.MemberId, first.Level, true, AttendanceAccess.View, false);
await Rejected(() => settings.SavePermissionsAsync(helper, limit), 403, "Assistant cannot change own permissions");
await Rejected(() => settings.SavePermissionsAsync(Account("owner2", "Teacher"), limit), 404, "Permission changes isolated by workspace");
await Rejected(() => settings.SavePermissionsAsync(teacher, limit with { Level = (AttendanceAccess)99 }), 400, "Unknown level rejected");
await settings.SavePermissionsAsync(teacher, limit);
await Rejected(() => settings.SavePermissionsAsync(teacher, limit), 409, "Stale permission edit rejected");
var groupService = new GroupService(factory);
Check(!await groupService.ApplyActionAsync(helper, 1, "child1", GroupMemberAction.Ban), "Student management denied");
Check((await groupService.GetTransferTargetsAsync(helper, 2))!.Count == 0, "Restricted transfer destination excluded");
Check((await reader.GetRegisterAsync(helper, 91))?.Level == AttendanceAccess.View, "View only can open register");
async Task Denied(Func<Task> action, string label)
{
    try { await action(); throw new Exception(label); }
    catch (UnauthorizedAccessException) { Check(true, label); }
}
var mark = new SaveAttendanceRequest { Entries = [new AttendanceEntry { StudentId = 1, Status = AttendanceStatus.Present }] };
await Denied(() => reader.SaveRegisterAsync(helper, 91, mark), "View only cannot save");
await settings.SavePermissionsAsync(teacher, new(first.MemberId, AttendanceAccess.View, false, AttendanceAccess.Mark, false));
await reader.SaveRegisterAsync(helper, 91, mark);
var record = await db.AttendanceRecords.SingleAsync(r => r.SessionId == 91);
Check(record.Status == AttendanceStatus.Present, "Mark new can record first attendance");
mark.Entries[0].Note = "edited";
await Denied(() => reader.SaveRegisterAsync(helper, 91, mark), "Mark new cannot edit saved notes");
await Denied(() => reader.CorrectAsync(helper, record.Id, new() { Status = AttendanceStatus.Late, Reason = "Late" }),
    "Mark new cannot correct from history");
await settings.SavePermissionsAsync(teacher, new(first.MemberId, AttendanceAccess.Mark, false, AttendanceAccess.Blocked, true));
Check(await reader.GetRegisterAsync(helper, 91) == null && (await reader.GetGroupsAsync(helper)).Single().Id == 2,
    "No access blocks direct register but leaves second group visible");
Check((await settings.GetPermissionsAsync(teacher)).Single(x => x.GroupName == "Physics").Level == AttendanceAccess.Correct,
    "Same assistant retains independent group permissions");
Check(await db.WorkspaceAuditEntries.CountAsync(a => a.Action == "staff.permissions") == 3, "Permission changes audited");

db.Quizzes.AddRange(
    new Quiz { Id = 41, WorkspaceId = 1, GroupId = 1, Title = "Maths", IsPublished = true, AvailableUntilUtc = now.AddDays(2) },
    new Quiz { Id = 42, WorkspaceId = 1, GroupId = 2, Title = "Physics", IsPublished = true, AvailableUntilUtc = now.AddDays(-1) });
QuizAttempt Result(int quiz, decimal score, int number, bool published) => new()
{
    WorkspaceId = 1, StudentId = 1, QuizId = quiz, Score = score, MaxScore = 10, PassingPercent = 70,
    Status = AttemptStatus.Graded, AttemptNumber = number, PublishedAtUtc = published ? now : null,
    StartedAtUtc = instant, SubmittedAtUtc = instant
};
db.QuizAttempts.AddRange(Result(41, 4, 1, true), Result(41, 7, 2, true),
    Result(41, 10, 3, false), Result(42, 5, 1, false));
await db.SaveChangesAsync();
var academic = await settings.GetAcademicReportAsync(teacher, null, null, null, null);
Check(academic.Passed == 1 && academic.Failed == 1 && academic.PassRate == 50 &&
    academic.Rows.Single(x => x.Id == 1).Results.Count == 3, "Best visible quiz attempt and closed quiz counted once");
Check(academic.Rows.Single(x => x.Id == 2).Average == null && academic.Average == 66.7m,
    "Unpublished homework and missing results do not lower averages");
var maths = await settings.GetAcademicReportAsync(teacher, 1, 1, null, null);
Check(maths.Rows.Single().Homework == 1 && maths.PassRate == 100 && maths.Average == 75,
    "Group report includes workspace homework and excludes other groups");
var day = new DateOnly(2026, 12, 14);
var dated = await settings.GetAcademicReportAsync(teacher, 1, 1, day, day);
Check(dated.Passed == 1 && (await settings.GetAcademicReportAsync(teacher, 1, 1, null, day.AddDays(-1))).Passed == 0,
    "Submission range includes local midnight boundary");
await Rejected(() => settings.GetAcademicReportAsync(helper, null, null, null, null), 403, "Academic reports require teacher");
await Rejected(() => settings.GetAcademicReportAsync(Account("owner2", "Teacher"), 1, null, null, null), 404, "Foreign group blocked");
await Rejected(() => settings.GetAcademicReportAsync(Account("owner2", "Teacher"), null, 1, null, null), 404, "Foreign student blocked");
await Rejected(() => settings.GetAcademicReportAsync(teacher, null, null, day, day.AddDays(-1)), 400, "Reversed report range blocked");
using (var file = new MemoryStream(AcademicWorkbook.Create(maths)))
using (var book = new ClosedXML.Excel.XLWorkbook(file))
{
    Check(book.Worksheet("Students").Cell("C4").GetDouble() == .75 &&
        book.Worksheet("Results").LastRowUsed()!.RowNumber() == 5, "Excel opens with filtered numeric results");
}

var month = new DateOnly(2026, 12, 1);
db.Roles.Add(new Microsoft.AspNetCore.Identity.IdentityRole { Id = "parentRole", Name = AppRoles.Parent });
db.UserRoles.Add(new Microsoft.AspNetCore.Identity.IdentityUserRole<string> { RoleId = "parentRole", UserId = "a" });
var linkedChild = (await db.Users.FindAsync("child1"))!;
linkedChild.ParentLinkStatus = ParentLinks.Confirmed;
await db.SaveChangesAsync();
var preview = await settings.PreviewMonthlyAsync(teacher, 1, month);
Check(preview.Recipient != null && preview.Report.Student.Passed == 1 && preview.Report.Student.Failed == 1,
    "December preview uses best quiz scores");
await Rejected(() => settings.PreviewMonthlyAsync(helper, 1, month), 403, "Assistant cannot preview monthly report");
await Rejected(() => settings.PreviewMonthlyAsync(Account("owner2","Teacher"), 1, month), 404, "Foreign profile rejected");
await Rejected(() => settings.PublishMonthlyAsync(teacher, 3, month, preview.Token, ""), 409, "Pending link cannot receive publication");
await Rejected(() => settings.PublishMonthlyAsync(teacher, 1, month, "stale", ""), 409, "Preview must match before publication");
var receipt = await settings.PublishMonthlyAsync(teacher, 1, month, preview.Token, "  Keep going  ");
var copy = (await settings.ParentPublicationsAsync(Account("a"), receipt.Id)).Single();
Check(copy.Report.Note == "Keep going" && copy.Report.Student.Average == preview.Report.Student.Average,
    "Parent receives reviewed grades and note");
await Rejected(() => settings.ParentPublicationsAsync(Account("b"), receipt.Id), 404, "Other family cannot read publication");
await Rejected(() => settings.ParentPublicationsAsync(learner, receipt.Id), 403, "Student cannot open parent publication");
await Rejected(() => settings.PublishMonthlyAsync(teacher, 1, month, preview.Token, "again"), 409, "Replay blocked");
var refreshed = await settings.PreviewMonthlyAsync(teacher, 1, month);
await Rejected(() => settings.PublishMonthlyAsync(teacher, 1, month, refreshed.Token, "Keep going"), 409, "Identical report not republished");
var corrected = await settings.PublishMonthlyAsync(teacher, 1, month, refreshed.Token, "Updated note");
Check(corrected.Id == receipt.Id && (await settings.ParentPublicationsAsync(Account("a"), null)).Single().Report.Note == "Updated note",
    "Correction replaces same-month publication");
linkedChild.ParentLinkStatus = ParentLinks.Declined;
await db.SaveChangesAsync();
await Rejected(() => settings.ParentPublicationsAsync(Account("a"), receipt.Id), 404, "Revoking link blocks previously published report");

// Linking requests: a second child of a parent who already has one.
foreach (var roleName in new[] { AppRoles.Parent, AppRoles.Teacher, AppRoles.Student })
{
    if (!await db.Roles.AnyAsync(r => r.Name == roleName))
        db.Roles.Add(new Microsoft.AspNetCore.Identity.IdentityRole { Id = "link-" + roleName, Name = roleName });
}
await db.SaveChangesAsync();
async Task<ApplicationUser> Person(string id, string roleName, string? phone = null, string? parentPhone = null)
{
    var person = new ApplicationUser { Id = id, FullName = id, PhoneNumber = phone, ParentPhoneNumber = parentPhone };
    db.Users.Add(person);
    var roleId = await db.Roles.Where(r => r.Name == roleName).Select(r => r.Id).FirstAsync();
    db.UserRoles.Add(new Microsoft.AspNetCore.Identity.IdentityUserRole<string> { UserId = id, RoleId = roleId });
    await db.SaveChangesAsync();
    return person;
}
await Person("mum", AppRoles.Parent, "01020000001");
await Person("samePhoneTeacher", AppRoles.Teacher, "+201020000001");
var second = await Person("second", AppRoles.Student, "01030000002", "010 2000 0001");
var third = await Person("third", AppRoles.Student, "01030000003", "01020000001");
var declinedChild = await Person("declinedChild", AppRoles.Student, "01030000004", "01020000001");
declinedChild.ParentLinkStatus = ParentLinks.Declined;
await db.SaveChangesAsync();
Check(await ParentLinkRequestService.FindAccountAsync(db, "01020000001") == "mum",
    "Parent account wins over a teacher on the same number");
var links = new ParentLinkRequestService(factory,
    new NotificationService(factory, null!, Microsoft.Extensions.Options.Options.Create(new ClassBridge.Configuration.EmailSettings())),
    Microsoft.Extensions.Logging.Abstractions.NullLogger<ParentLinkRequestService>.Instance);
var waiting = await links.GetRequestsAsync(Account("mum"));
Check(waiting.Select(r => r.StudentUserId).Order().SequenceEqual(["second", "third"]),
    "Unmatched students become requests, declined ones do not");
var notices = await db.Notifications.AsNoTracking().Where(n => n.RecipientUserId == "mum").ToListAsync();
Check(notices.Count == 2 && notices.All(n => n.WorkspaceId == null && n.LinkUrl == "/parent/links"),
    "Parent is notified once per request");
await links.GetRequestsAsync(Account("mum"));
Check(await db.Notifications.CountAsync(n => n.RecipientUserId == "mum") == 2, "Reloading does not notify again");
Check(!await links.AnswerAsync(Account("a"), "second", true), "Another parent cannot answer the request");
Check(await links.AnswerAsync(Account("mum"), "second", true) && await links.AnswerAsync(Account("mum"), "third", false),
    "Parent accepts and declines");
await db.Entry(second).ReloadAsync();
await db.Entry(third).ReloadAsync();
Check(second.ParentLinkStatus == ParentLinks.Confirmed && second.ParentUserId == "mum" &&
      third.ParentLinkStatus == ParentLinks.Declined && third.ParentUserId == null, "Answers are saved");
Check(!await links.AnswerAsync(Account("mum"), "second", false) && (await links.GetRequestsAsync(Account("mum"))).Count == 0,
    "Answered requests are gone");

fake.Requests = [new FamilyLinkRequest("child9", "Waiting Child", DateTime.UtcNow)];
var tabbed = await Render("dashboard");
Check(tabbed.Contains("Linking requests") && tabbed.Contains("text-bg-warning"), "Overview shows the request count");
var linkTab = await Render("links");
Check(linkTab.Contains("Waiting Child") && linkTab.Contains(">Accept<") && linkTab.Contains(">Decline<"), "Linking requests tab");
var rows = fake.Rows;
fake.Rows = [];
Check((await Render("dashboard")).Contains("/parent/links"), "Parent with no children is sent to the request");
Check((await Render("links")).Contains("Waiting Child"), "Requests show before any child is confirmed");
fake.Rows = rows;

Microsoft.AspNetCore.Mvc.IActionResult Landing(ClaimsPrincipal principal) => new ClassBridge.Pages.IndexModel
{
    PageContext = new() { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext { User = principal } }
}.OnGet();
Check(Landing(new ClaimsPrincipal(new ClaimsIdentity())) is Microsoft.AspNetCore.Mvc.RazorPages.PageResult,
    "Guest sees the public landing page");
foreach (var roleName in new[] { "Teacher", "Assistant", "Student", "Parent", "Admin" })
{
    var route = roleName == "Admin" ? "/admin" : $"/{roleName.ToLowerInvariant()}/dashboard";
    Check(Landing(Account("test", roleName)) is Microsoft.AspNetCore.Mvc.LocalRedirectResult r && r.Url == route,
        roleName + " bypasses the landing page");
}

public class AnnouncementsFake : DispatchProxy
{
    protected override object Invoke(MethodInfo? method, object?[]? args) =>
        Task.FromResult(new List<StudentAnnouncementItem>());
}

public class MistakesFake : DispatchProxy
{
    protected override object Invoke(MethodInfo? method, object?[]? args) =>
        Task.FromResult(new StudentMistakesResponse());
}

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
    public List<FamilyLinkRequest> Requests { get; set; } = [];
    protected override object Invoke(MethodInfo? method, object?[]? args) =>
        method?.Name == nameof(IParentGateway.GetFamilyAsync) ? Task.FromResult(Rows)
        : method?.Name == nameof(IParentGateway.GetLinkRequestsAsync) ? Task.FromResult(Requests)
        : throw new NotSupportedException();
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
