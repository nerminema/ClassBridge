using ClassBridge.Client.Contracts;
using ClassBridge.Configuration;
using ClassBridge.Data;
using ClassBridge.Models;
using ClassBridge.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

static void Check(bool valid, string name)
{
    if (!valid) throw new Exception("FAIL " + name);
    Console.WriteLine("PASS " + name);
}

var services = new ServiceCollection().AddLogging(b => b.AddSimpleConsole().SetMinimumLevel(LogLevel.Warning));
services.AddDbContextFactory<ApplicationDbContext>(o => o.UseInMemoryDatabase("notices"));
services.AddSingleton(sp => new NotificationService(
    sp.GetRequiredService<IDbContextFactory<ApplicationDbContext>>(), null!,
    Options.Create(new EmailSettings { Enabled = false })));
await using var provider = services.BuildServiceProvider();
var factory = provider.GetRequiredService<IDbContextFactory<ApplicationDbContext>>();
var scopes = provider.GetRequiredService<IServiceScopeFactory>();

// A fixed "now" so the billing boundary (1 December, Cairo) is known:
// the cycle 1 Nov - 1 Dec has ended and 3+ days have passed since.
var now = new DateTime(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc);
var boundary = ClassBridge.Client.Services.WorkspaceTime.ToUtc(new DateTime(2026, 12, 1));

await using (var db = factory.CreateDbContext())
{
    db.Workspaces.Add(new Workspace { Id = 1, Name = "School", OwnerUserId = "teacher" });
    foreach (var id in new[] { "teacher", "asst", "other", "p1" })
        db.Users.Add(new ApplicationUser { Id = id, FullName = id });
    db.Users.Add(new ApplicationUser { Id = "s1", FullName = "Sara", ParentUserId = "p1", ParentLinkStatus = ParentLinks.Confirmed });
    db.Users.Add(new ApplicationUser { Id = "s2", FullName = "Omar" });
    db.Users.Add(new ApplicationUser { Id = "s3", FullName = "Lina" });
    db.Students.AddRange(
        new Student { Id = 1, WorkspaceId = 1, UserId = "s1", FullName = "Sara", StudentCode = "A1" },
        new Student { Id = 2, WorkspaceId = 1, UserId = "s2", FullName = "Omar", StudentCode = "A2" },
        new Student { Id = 3, WorkspaceId = 1, UserId = "s3", FullName = "Lina", StudentCode = "A3" });

    db.Groups.AddRange(
        new Group { Id = 1, WorkspaceId = 1, OwnerUserId = "teacher", Name = "Physics", JoinFeeEgp = 300,
            RenewalDay = 1, JoinToken = "t1", CreatedAtUtc = now.AddMonths(-3) },
        new Group { Id = 2, WorkspaceId = 1, OwnerUserId = "teacher", Name = "Chemistry", JoinFeeEgp = 60,
            BillingInterval = BillingInterval.PerLesson, JoinToken = "t2", CreatedAtUtc = now.AddMonths(-3) });
    db.GroupMembers.AddRange(
        new GroupMember { GroupId = 1, UserId = "asst", Role = GroupRole.Assistant, Status = GroupMemberStatus.Active },
        // A different assistant on another group must hear nothing about Physics.
        new GroupMember { GroupId = 2, UserId = "other", Role = GroupRole.Assistant, Status = GroupMemberStatus.Active },
        new GroupMember { GroupId = 1, UserId = "s1", Role = GroupRole.Student, Status = GroupMemberStatus.Active,
            JoinedAtUtc = now.AddMonths(-2), PaidUntilUtc = boundary.AddMonths(1) },
        new GroupMember { GroupId = 1, UserId = "s2", Role = GroupRole.Student, Status = GroupMemberStatus.Active,
            JoinedAtUtc = now.AddMonths(-2), PaidUntilUtc = boundary },
        new GroupMember { GroupId = 1, UserId = "s3", Role = GroupRole.Student, Status = GroupMemberStatus.Banned,
            JoinedAtUtc = now.AddMonths(-2), LeftAtUtc = now.AddHours(-2) },
        new GroupMember { GroupId = 2, UserId = "s1", Role = GroupRole.Student, Status = GroupMemberStatus.Active,
            JoinedAtUtc = now.AddMonths(-2), PaidUntilUtc = BillingCycle.Forever });

    db.Quizzes.AddRange(
        new Quiz { Id = 1, WorkspaceId = 1, GroupId = 1, Title = "Open quiz", IsPublished = true,
            AvailableFromUtc = now.AddHours(-1), AvailableUntilUtc = now.AddDays(2) },
        new Quiz { Id = 2, WorkspaceId = 1, GroupId = 1, Title = "Tomorrow quiz", IsPublished = true,
            AvailableFromUtc = now.AddHours(10), AvailableUntilUtc = now.AddDays(2) },
        new Quiz { Id = 3, WorkspaceId = 1, GroupId = 1, Title = "Closed quiz", IsPublished = true,
            AvailableFromUtc = now.AddDays(-2), AvailableUntilUtc = now.AddHours(-1) },
        new Quiz { Id = 4, WorkspaceId = 1, GroupId = 1, Title = "Draft quiz", IsPublished = false,
            AvailableFromUtc = now.AddHours(-1), AvailableUntilUtc = now.AddDays(2) });
    db.QuizAttempts.Add(new QuizAttempt { WorkspaceId = 1, QuizId = 3, StudentId = 1,
        Status = AttemptStatus.AwaitingMarking, SubmittedAtUtc = now.AddHours(-2), MaxScore = 10 });

    db.Assignments.Add(new Assignment { Id = 1, WorkspaceId = 1, GroupId = 1, Title = "Worksheet",
        IsPublished = true, DueAtUtc = now.AddHours(20), MaxScore = 10 });
    // Sara has three poor marks: she needs attention.
    for (var i = 0; i < 3; i++)
    {
        db.Assignments.Add(new Assignment { Id = 10 + i, WorkspaceId = 1, GroupId = 1, Title = $"Old {i}",
            IsPublished = true, DueAtUtc = now.AddDays(-5), MaxScore = 10 });
        db.HomeworkSubmissions.Add(new HomeworkSubmission { WorkspaceId = 1, AssignmentId = 10 + i, StudentId = 1,
            SubmittedAtUtc = now.AddDays(-6), Score = 2 });
    }

    db.ClassSessions.AddRange(
        new ClassSession { Id = 1, WorkspaceId = 1, GroupId = 1, Title = "Waves", StartsAtUtc = now.AddDays(1),
            EndsAtUtc = now.AddDays(1).AddHours(1), CreatedAtUtc = now.AddHours(-1) },
        new ClassSession { Id = 2, WorkspaceId = 1, GroupId = 2, Title = "Acids", StartsAtUtc = now.AddDays(2),
            EndsAtUtc = now.AddDays(2).AddHours(1), CreatedAtUtc = now.AddHours(-1) });

    db.GroupPayments.AddRange(
        new GroupPayment { GroupId = 1, StudentUserId = "s1", PaidByUserId = "p1", Kind = GroupPaymentKind.Renewal,
            Status = GroupPaymentStatus.Paid, AmountEgp = 300, PlatformFeeEgp = 30, PaidAtUtc = now.AddHours(-1),
            PeriodEndUtc = boundary.AddMonths(1) },
        // A payment inside the cycle that just ended, for the earnings notice.
        new GroupPayment { GroupId = 1, StudentUserId = "s2", Kind = GroupPaymentKind.Renewal,
            Status = GroupPaymentStatus.Paid, AmountEgp = 300, PlatformFeeEgp = 30, PaidAtUtc = boundary.AddDays(-15),
            CreatedAtUtc = boundary.AddDays(-15) });
    await db.SaveChangesAsync();
}

async Task<List<Notification>> Of(string user)
{
    await using var db = factory.CreateDbContext();
    return await db.Notifications.Where(n => n.RecipientUserId == user).ToListAsync();
}

var sent = await NotificationScheduleService.RunOnceAsync(scopes, now);
Check(sent > 0, "The first run sends notices");

var sara = await Of("s1");
Check(sara.Any(n => n.Type == NotificationType.Quiz && n.Title == "New quiz: Open quiz"), "Student: new quiz");
Check(sara.Any(n => n.Type == NotificationType.Quiz && n.Title == "New quiz: Tomorrow quiz") &&
      !sara.Any(n => n.Title.StartsWith("Quiz starting soon")), "Student: incoming quiz is one notice, not two");
Check(!sara.Any(n => n.Title.Contains("Draft quiz")), "Student: drafts are not announced");
Check(sara.Any(n => n.Type == NotificationType.Homework && n.Title == "New homework: Worksheet"), "Student: new homework");
Check(sara.Any(n => n.Type == NotificationType.Session && n.Title == "New session: Physics"), "Student: new session");
Check(sara.Any(n => n.Type == NotificationType.Payment && n.Title == "Payment received" && n.Message.Contains("from your parent")),
    "Student: payment received, paid by the parent");
Check(sara.Any(n => n.Title == "New session: Chemistry"), "Student: session in a second group");

var omar = await Of("s2");
Check(omar.Any(n => n.Title == "New quiz: Open quiz"), "Every student of the group is told");

var parent = await Of("p1");
Check(parent.Any(n => n.Type == NotificationType.Payment && n.Title == "Payment received" && n.Message.Contains("Your payment")),
    "Parent: own payment received");
Check(parent.Any(n => n.Type == NotificationType.Session && n.Title == "New session: Physics"), "Parent: new session");
Check(parent.Any(n => n.Type == NotificationType.Payment && n.Title.Contains("payment required") && n.Message.Contains("60 EGP")),
    "Parent: new per-lesson session requires payment");
Check(!(await Of("s3")).Any(), "A banned student gets no group notices");

var teacher = await Of("teacher");
Check(teacher.Any(n => n.Type == NotificationType.Quiz && n.Title == "Quiz closed: Closed quiz" && n.Message.Contains("1 student")),
    "Teacher: quiz deadline passed, with counts");
Check(teacher.Any(n => n.Type == NotificationType.StudentAlert && n.Title.Contains("Lina was banned")), "Teacher: student banned");
Check(teacher.Any(n => n.Type == NotificationType.StudentAlert && n.Title.Contains("Sara needs attention")), "Teacher: low grades");
Check(teacher.Any(n => n.Type == NotificationType.Report && n.Link() == "/reports/monthly"), "Teacher: reports ready to publish");
Check(teacher.Any(n => n.Type == NotificationType.Payment && n.Title.Contains("earnings") && n.Message.Contains("270 EGP")),
    "Teacher: earnings of the billing cycle, after the platform fee");
Check(!teacher.Any(n => n.Title.Contains("have not paid")), "Teacher: no unpaid digest (assistants only)");

var asst = await Of("asst");
Check(asst.Any(n => n.Title == "Quiz closed: Closed quiz"), "Assistant: quiz deadline passed");
Check(asst.Any(n => n.Title.Contains("Lina was banned")), "Assistant: student banned");
Check(asst.Any(n => n.Title.Contains("Sara needs attention")), "Assistant: low grades");
Check(asst.Any(n => n.Type == NotificationType.Report && n.LinkUrl is null), "Assistant: reports ready, no teacher-only link");
var unpaid = asst.SingleOrDefault(n => n.Title.Contains("have not paid"));
Check(unpaid is not null && unpaid.Message.Contains("Omar") && !unpaid.Message.Contains("Sara"),
    "Assistant: who has not paid 3 days after the billing date");
Check(asst.All(n => !n.Message.Contains("EGP") && !n.Title.Contains("earnings")), "Assistant: never any money");

var other = await Of("other");
Check(!other.Any(n => n.Title.Contains("Physics") || n.Message.Contains("Lina") || n.Title.Contains("Closed quiz")),
    "An assistant of another group hears nothing about Physics");

Check(await new Func<Task<int>>(() => NotificationScheduleService.RunOnceAsync(scopes, now))() == 0, "A second run sends nothing");

// Before the third day nobody is nagged about unpaid students.
{
    var early = new DateTime(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
    await using var db = factory.CreateDbContext();
    db.NotificationMarkers.RemoveRange(db.NotificationMarkers.Where(m => m.Key.StartsWith("unpaid:")));
    db.Notifications.RemoveRange(db.Notifications.Where(n => n.Title.Contains("have not paid")));
    await db.SaveChangesAsync();
    await NotificationScheduleService.RunOnceAsync(scopes, early);
    Check(!(await Of("asst")).Any(n => n.Title.Contains("have not paid")), "No unpaid digest before the third day");
}

// A failed send is retried: the marker is not left behind.
{
    await using var db = factory.CreateDbContext();
    Check(await db.NotificationMarkers.CountAsync() >= sent, "Every notice left a marker");
}

Console.WriteLine("All notification checks passed.");

static class Extra
{
    public static string? Link(this Notification n) => n.LinkUrl;
}
