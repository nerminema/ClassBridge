// Organization accounts: who can see what, what moving a group to another
// teacher carries with it, and that independent teachers are untouched.
// Needs SQL Server, because the move works on stored files with plain SQL.
// Give a connection string for a throwaway database; it is deleted and
// created again:
//   dotnet run -c Release --project tests/OrganizationSmoke/OrganizationSmoke.csproj -- "Server=localhost\SQLEXPRESS02;Database=ClassBridge_scratch_orgsmoke;Trusted_Connection=True;TrustServerCertificate=True"
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using ClassBridge.Client.Contracts;
using ClassBridge.Configuration;
using ClassBridge.Data;
using ClassBridge.Models;
using ClassBridge.Services;
using ClassBridge.Services.Payments;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

if (args.Length == 0)
{
    Console.Error.WriteLine("Give a connection string for a throwaway SQL Server database.");
    return 2;
}

var connection = args[0];
var databaseName = new SqlConnectionStringBuilder(connection).InitialCatalog;
if (!databaseName.Contains("scratch", StringComparison.OrdinalIgnoreCase) &&
    !databaseName.Contains("smoke", StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine($"This test deletes its database, so '{databaseName}' must have scratch or smoke in its name.");
    return 2;
}

var root = Path.Combine(Path.GetTempPath(), "classbridge-org-smoke-" + Guid.NewGuid().ToString("N"));
var recordingRoot = Path.Combine(root, "recordings");
Directory.CreateDirectory(recordingRoot);

// ------------------------------------------------------------- the services

var auth = new TestAuth();
var environment = new TestEnvironment(root);
var services = new ServiceCollection();
services.AddLogging(logging => logging.AddConsole().SetMinimumLevel(LogLevel.Error)
    .AddFilter("ClassBridge.Services.GroupHandoverService", LogLevel.None));
services.AddDbContextFactory<ApplicationDbContext>(o => o.UseSqlServer(connection));
services.AddScoped(sp => sp.GetRequiredService<IDbContextFactory<ApplicationDbContext>>().CreateDbContext());
services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
services.AddIdentityCore<ApplicationUser>(o => o.User.RequireUniqueEmail = true)
    .AddRoles<IdentityRole>().AddEntityFrameworkStores<ApplicationDbContext>().AddDefaultTokenProviders();
services.AddSingleton<AuthenticationStateProvider>(auth);
services.AddSingleton<IWebHostEnvironment>(environment);
services.AddSingleton<IHostEnvironment>(environment);
services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
    .AddInMemoryCollection(new Dictionary<string, string?> { ["QuizRecordings:Folder"] = recordingRoot })
    .Build());
services.AddHttpClient();
services.AddSingleton(new DbFileStore(connection));
services.AddSingleton<HomeworkFileStorage>();
services.AddSingleton<QuizRecordingFiles>();
services.AddSingleton<TeacherGoogle>();
services.AddSingleton<IPaymentGateway, FakePaymentGateway>();
services.AddSingleton(sp => new NotificationService(
    sp.GetRequiredService<IDbContextFactory<ApplicationDbContext>>(), null!,
    Options.Create(new EmailSettings { Enabled = false })));

foreach (var type in new[]
         {
             typeof(OrganizationPeopleService), typeof(OrganizationGroupsService), typeof(GroupService),
             typeof(GroupHandoverService), typeof(GroupJoinService), typeof(EarningsService),
             typeof(OrganizationMoneyService), typeof(GroupPriceRequestService),
             typeof(OrganizationAnnouncementService), typeof(OrganizationDashboardService),
             typeof(GroupPerformanceService), typeof(ServerOrganizationContextGateway),
             typeof(StudentAnnouncementsService), typeof(LessonService), typeof(AssignmentService),
             typeof(QuizService), typeof(SessionService), typeof(SubmissionService), typeof(StudentService),
             typeof(StudentWorkService), typeof(QuizRecordingService)
         })
{
    services.AddTransient(type);
}

await using var provider = services.BuildServiceProvider();
await using var scope = provider.CreateAsyncScope();
var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
var factory = provider.GetRequiredService<IDbContextFactory<ApplicationDbContext>>();
var store = provider.GetRequiredService<DbFileStore>();
var recordings = provider.GetRequiredService<QuizRecordingFiles>();
T Get<T>() where T : notnull => provider.GetRequiredService<T>();

var people = Get<OrganizationPeopleService>();
var organizationGroups = Get<OrganizationGroupsService>();
var groupService = Get<GroupService>();
var join = Get<GroupJoinService>();
var earnings = Get<EarningsService>();
var money = Get<OrganizationMoneyService>();
var prices = Get<GroupPriceRequestService>();
var notices = Get<OrganizationAnnouncementService>();
var dashboards = Get<OrganizationDashboardService>();
var performance = Get<GroupPerformanceService>();
var contexts = Get<ServerOrganizationContextGateway>();
var latest = Get<StudentAnnouncementsService>();
var lessonService = Get<LessonService>();
var assignmentService = Get<AssignmentService>();
var quizService = Get<QuizService>();
var sessionService = Get<SessionService>();
var submissionService = Get<SubmissionService>();
var studentService = Get<StudentService>();
var studentWork = Get<StudentWorkService>();
var recordingService = Get<QuizRecordingService>();

await using var db = factory.CreateDbContext();
await db.Database.EnsureDeletedAsync();
await db.Database.EnsureCreatedAsync();

// ----------------------------------------------------------------- helpers

var passed = 0;

void Check(bool valid, string name)
{
    if (!valid) throw new Exception("FAILED: " + name);
    passed++;
    Console.WriteLine("PASS " + name);
}

static bool IsRefusal(Exception e) => e is UnauthorizedAccessException or KeyNotFoundException
    or ValidationException or OrganizationOperationException or AdminOperationException
    or StudentOperationException or WorkspaceOperationException;

async Task Refused(Func<Task> action, int status, string name)
{
    try { await action(); }
    catch (OrganizationOperationException e) when (e.StatusCode == status) { Check(true, name); return; }
    catch (AdminOperationException e) when (e.StatusCode == status) { Check(true, name); return; }
    Check(false, name + " (not refused)");
}

// Nothing comes back: null, or a refusal.
async Task Hidden<T>(Func<Task<T>> read, string name)
{
    try { Check(await read() is null, name); }
    catch (Exception e) when (IsRefusal(e)) { Check(true, name); }
}

static ClaimsPrincipal Account(string id, string role) => new(new ClaimsIdentity(
    [new Claim(ClaimTypes.NameIdentifier, id), new Claim(ClaimTypes.Role, role)], "Test"));

void As(ClaimsPrincipal user) => auth.User = user;

async Task<T> Query<T>(Func<ApplicationDbContext, Task<T>> query)
{
    await using var context = factory.CreateDbContext();
    return await query(context);
}

async Task<T> Save<T>(T entity) where T : class
{
    db.Add(entity);
    await db.SaveChangesAsync();
    return entity;
}

void Require(IdentityResult result)
{
    if (!result.Succeeded) throw new Exception(string.Join(" ", result.Errors.Select(e => e.Description)));
}

async Task<ApplicationUser> NewUser(string email, string name, string role)
{
    var user = new ApplicationUser { UserName = email, Email = email, FullName = name };
    Require(await users.CreateAsync(user, "Passw0rd!23"));
    Require(await users.AddToRoleAsync(user, role));
    return user;
}

async Task<(int Id, ClaimsPrincipal Owner)> NewOrganization(string letter)
{
    var owner = await NewUser($"owner@{letter}.test", $"Owner {letter}", AppRoles.Organization);
    var organization = await Save(new Organization
    {
        Name = $"Centre {letter}", Address = "1 Street", Phone = "01000000000", OwnerUserId = owner.Id
    });
    await Save(new OrganizationMember
    {
        OrganizationId = organization.Id, UserId = owner.Id, Kind = OrganizationMemberKind.Owner
    });
    return (organization.Id, Account(owner.Id, AppRoles.Organization));
}

async Task<string> Add(OrganizationMemberKind kind, ClaimsPrincipal by, NewOrganizationPerson person)
{
    As(by);
    await people.CreateAsync(kind, person);
    return (await users.FindByEmailAsync(person.Email))!.Id;
}

Task<Workspace> WorkspaceOf(string ownerId) =>
    Query(c => c.Workspaces.AsNoTracking().SingleAsync(w => w.OwnerUserId == ownerId));

async Task Put(string area, int workspaceId, string name, string text) =>
    await store.SaveAsync(DbFileStore.Key(area, workspaceId, name),
        new MemoryStream(Encoding.UTF8.GetBytes(text)), 1_000_000, "Too big.");

string? Text(string area, int workspaceId, string name)
{
    using var stream = store.Open(DbFileStore.Key(area, workspaceId, name));
    if (stream is null) return null;
    using var reader = new StreamReader(stream);
    return reader.ReadToEnd();
}

string[] RecordingsOnDisk() => Directory.EnumerateFiles(recordingRoot, "*", SearchOption.AllDirectories)
    .Select(p => Path.GetRelativePath(recordingRoot, p).Replace('\\', '/'))
    .Order(StringComparer.Ordinal)
    .ToArray();

// Everything a move touches, as one string, so "nothing changed" is exact.
Task<string> Snapshot() => Query(async c => JsonSerializer.Serialize(new
{
    Groups = await c.Groups.OrderBy(x => x.Id)
        .Select(x => new { x.Id, x.WorkspaceId, x.OwnerUserId, x.SubjectId, x.TermId, x.UpdatedAtUtc }).ToListAsync(),
    Members = await c.GroupMembers.OrderBy(x => x.Id)
        .Select(x => new { x.Id, x.UserId, x.Role, x.Status }).ToListAsync(),
    Students = await c.Students.OrderBy(x => x.Id)
        .Select(x => new { x.Id, x.WorkspaceId, x.StudentCode, x.UserId, x.IsArchived }).ToListAsync(),
    WorkspaceMembers = await c.WorkspaceMembers.OrderBy(x => x.WorkspaceId).ThenBy(x => x.UserId)
        .Select(x => new { x.WorkspaceId, x.UserId, x.IsActive }).ToListAsync(),
    Sessions = await c.ClassSessions.OrderBy(x => x.Id).Select(x => new { x.Id, x.WorkspaceId }).ToListAsync(),
    Attendance = await c.AttendanceRecords.OrderBy(x => x.Id)
        .Select(x => new { x.Id, x.WorkspaceId, x.StudentId }).ToListAsync(),
    Lessons = await c.Lessons.OrderBy(x => x.Id).Select(x => new { x.Id, x.WorkspaceId, x.SessionId }).ToListAsync(),
    Materials = await c.LessonMaterials.OrderBy(x => x.Id).Select(x => new { x.Id, x.WorkspaceId }).ToListAsync(),
    Bank = await c.QuestionBankItems.OrderBy(x => x.Id).Select(x => new { x.Id, x.WorkspaceId }).ToListAsync(),
    Assignments = await c.Assignments.OrderBy(x => x.Id)
        .Select(x => new { x.Id, x.WorkspaceId, x.GoogleFormId, x.EbookId }).ToListAsync(),
    Attachments = await c.AssignmentMaterials.OrderBy(x => x.Id).Select(x => new { x.Id, x.WorkspaceId }).ToListAsync(),
    Submissions = await c.HomeworkSubmissions.OrderBy(x => x.Id)
        .Select(x => new { x.Id, x.WorkspaceId, x.StudentId }).ToListAsync(),
    HandedIn = await c.HomeworkSubmissionFiles.OrderBy(x => x.Id).Select(x => new { x.Id, x.WorkspaceId }).ToListAsync(),
    Quizzes = await c.Quizzes.OrderBy(x => x.Id).Select(x => new { x.Id, x.WorkspaceId }).ToListAsync(),
    Questions = await c.QuizQuestions.OrderBy(x => x.Id)
        .Select(x => new { x.Id, x.WorkspaceId, x.BankItemId }).ToListAsync(),
    Attempts = await c.QuizAttempts.OrderBy(x => x.Id)
        .Select(x => new { x.Id, x.WorkspaceId, x.StudentId }).ToListAsync(),
    Ebooks = await c.Ebooks.OrderBy(x => x.Id).Select(x => new { x.Id, x.WorkspaceId }).ToListAsync(),
    EbookAttempts = await c.EbookAttempts.OrderBy(x => x.Id)
        .Select(x => new { x.Id, x.WorkspaceId, x.StudentId, x.AssignmentId }).ToListAsync(),
    Answers = await c.EbookAnswers.OrderBy(x => x.Id).Select(x => new { x.Id, x.AttachmentKey }).ToListAsync(),
    Revisions = await c.GradeRevisions.OrderBy(x => x.Id).Select(x => new { x.Id, x.WorkspaceId }).ToListAsync(),
    Announcements = await c.Announcements.OrderBy(x => x.Id).Select(x => new { x.Id, x.WorkspaceId }).ToListAsync(),
    Payments = await c.GroupPayments.OrderBy(x => x.Id).Select(x => new { x.Id, x.TeacherUserId }).ToListAsync(),
    Requests = await c.GroupPriceRequests.OrderBy(x => x.Id).Select(x => new { x.Id, x.Status }).ToListAsync(),
    Files = await c.StoredFiles.OrderBy(x => x.Key).Select(x => x.Key).ToListAsync(),
    Notifications = await c.Notifications.CountAsync(),
    Audit = await c.WorkspaceAuditEntries.CountAsync() + await c.OrganizationAuditEntries.CountAsync(),
    Recordings = RecordingsOnDisk()
}));

// -------------------------------------------------------------- the people

foreach (var role in AppRoles.All) Require(await roles.CreateAsync(new IdentityRole(role)));

var (orgA, ownerA) = await NewOrganization("A");
var (orgB, ownerB) = await NewOrganization("B");

var t1 = await Add(OrganizationMemberKind.Teacher, ownerA,
    new() { FullName = "Tarek One", Email = "t1@a.test", MaySeeEarnings = true });
var t2 = await Add(OrganizationMemberKind.Teacher, ownerA, new() { FullName = "Mona Two", Email = "t2@a.test" });
var aa = await Add(OrganizationMemberKind.Assistant, ownerA, new() { FullName = "Ali Helper", Email = "aa@a.test" });
var mg = await Add(OrganizationMemberKind.Manager, ownerA,
    new() { FullName = "Gina Groups", Email = "mg@a.test", CanManageGroups = true });
var mm = await Add(OrganizationMemberKind.Manager, ownerA,
    new() { FullName = "Maged Money", Email = "mm@a.test", CanManageMoney = true });
var tb = await Add(OrganizationMemberKind.Teacher, ownerB, new() { FullName = "Bee Teacher", Email = "tb@b.test" });

var t1P = Account(t1, AppRoles.Teacher);
var t2P = Account(t2, AppRoles.Teacher);
var tbP = Account(tb, AppRoles.Teacher);
var aaP = Account(aa, AppRoles.Assistant);
var mgP = Account(mg, AppRoles.OrganizationManager);
var mmP = Account(mm, AppRoles.OrganizationManager);

var ind = (await NewUser("ida@x.test", "Ida Independent", AppRoles.Teacher)).Id;
var indP = Account(ind, AppRoles.Teacher);
var indWorkspace = await Save(new Workspace
{
    Name = "Ida", OwnerUserId = ind, Members = { new WorkspaceMember { UserId = ind } }
});
var freeAssistant = (await NewUser("free@x.test", "Free Fred", AppRoles.Assistant)).Id;

var parent = await NewUser("p1@x.test", "Parent Hoda", AppRoles.Parent);
var sara = await NewUser("s1@x.test", "Sara Student", AppRoles.Student);
var sami = (await NewUser("s2@x.test", "Sami Student", AppRoles.Student)).Id;
var salma = (await NewUser("s3@x.test", "Salma Student", AppRoles.Student)).Id;
var s1 = sara.Id;
var s2 = sami;
var s3 = salma;
sara.ParentUserId = parent.Id;
sara.ParentLinkStatus = ParentLinks.Confirmed;
Require(await users.UpdateAsync(sara));
var p1 = parent.Id;
var s1P = Account(s1, AppRoles.Student);
var s2P = Account(s2, AppRoles.Student);
var s3P = Account(s3, AppRoles.Student);
var p1P = Account(p1, AppRoles.Parent);

var ws1 = (await WorkspaceOf(t1)).Id;
var ws2 = (await WorkspaceOf(t2)).Id;
var wsB = (await WorkspaceOf(tb)).Id;
Check((await WorkspaceOf(t1)).OrganizationId == orgA && (await WorkspaceOf(tb)).OrganizationId == orgB,
    "Each teacher gets a workspace inside their organization");

// ---------------------------------------------------------------- the groups

var physics1 = await Save(new Subject { WorkspaceId = ws1, Name = "Physics" });
var term = await Save(new AcademicTerm
{
    WorkspaceId = ws1, Name = "Term 1", StartsOn = new DateOnly(2026, 9, 1), EndsOn = new DateOnly(2027, 1, 31)
});
var physics2 = await Save(new Subject { WorkspaceId = ws2, Name = "Physics" });

As(ownerA);
var g1 = await organizationGroups.CreateAsync(t1, new SaveGroupRequest
{
    Name = "Physics Saturday", SubjectId = physics1.Id, TermId = term.Id, JoinFeeEgp = 400
});
var g2 = await organizationGroups.CreateAsync(t1, new SaveGroupRequest { Name = "Chemistry", JoinFeeEgp = 300 });
var g3 = await organizationGroups.CreateAsync(t2, new SaveGroupRequest { Name = "Maths", JoinFeeEgp = 300 });
As(ownerB);
var gb = await organizationGroups.CreateAsync(tb, new SaveGroupRequest { Name = "Biology", JoinFeeEgp = 300 });
var gInd = (await groupService.CreateGroupAsync(indP, new SaveGroupRequest { Name = "Ida group", JoinFeeEgp = 250 })).Id;

async Task Join(ClaimsPrincipal student, int groupId)
{
    var token = await Query(c => c.Groups.Where(g => g.Id == groupId).Select(g => g.JoinToken).SingleAsync());
    if (await join.JoinAsync(student, token) is null) throw new Exception("Could not join group " + groupId);
}

await Join(s1P, g1);
await Join(s2P, g1);
await Join(s2P, g2);
await Join(s3P, g3);
await Join(s1P, gInd);

Task<Student> Profile(int workspaceId, string userId) =>
    Query(c => c.Students.AsNoTracking().SingleAsync(s => s.WorkspaceId == workspaceId && s.UserId == userId));

var sara1 = await Profile(ws1, s1);
var sami1 = await Profile(ws1, s2);
// As when the teacher links the parent to their student.
await Save(new WorkspaceMember { WorkspaceId = ws1, UserId = p1 });
var walkIn1 = await Save(new Student
{
    WorkspaceId = ws1, StudentCode = "WALK-1", FullName = "Walid Walkin", Email = "walk@x.test"
});
var walkIn2 = await Save(new Student
{
    WorkspaceId = ws2, StudentCode = "WALK-9", FullName = "Walid Walkin", Email = "walk@x.test"
});
// Someone of the new teacher's already has Sara's code.
await Save(new Student { WorkspaceId = ws2, StudentCode = sara1.StudentCode, FullName = "Code Holder" });

await using (var context = factory.CreateDbContext())
{
    Check(await OrganizationAccess.AssistantProblemAsync(context, ws1, aa) is null,
        "An organization's assistant can help its teachers");
    Check(await OrganizationAccess.AssistantProblemAsync(context, ws1, freeAssistant) is not null,
        "An outside assistant cannot help an organization's teacher");
    Check(await OrganizationAccess.AssistantProblemAsync(context, indWorkspace.Id, freeAssistant) is null,
        "An independent teacher adds a free assistant as before");
    Check(await OrganizationAccess.AssistantProblemAsync(context, indWorkspace.Id, aa) is not null,
        "An independent teacher cannot take an organization's assistant");
}

await Save(new GroupMember { GroupId = g1, UserId = aa, Role = GroupRole.Assistant });
await Save(new WorkspaceMember { WorkspaceId = ws1, UserId = aa });
await using (var context = factory.CreateDbContext())
{
    Check(await OrganizationAccess.AssistantProblemAsync(context, ws2, aa) is not null,
        "An assistant helps one teacher at a time");
}

// ------------------------------------------------------- the teaching work

var now = DateTime.UtcNow;
var session = await Save(new ClassSession
{
    WorkspaceId = ws1, GroupId = g1, Title = "Week 1",
    StartsAtUtc = now.AddDays(-7), EndsAtUtc = now.AddDays(-7).AddHours(2)
});
foreach (var (student, status) in new[]
         {
             (sara1.Id, AttendanceStatus.Present), (sami1.Id, AttendanceStatus.Absent),
             (walkIn1.Id, AttendanceStatus.Late)
         })
{
    await Save(new AttendanceRecord
    {
        WorkspaceId = ws1, SessionId = session.Id, StudentId = student, Status = status, MarkedByUserId = t1
    });
}

var l1 = await Save(new Lesson { WorkspaceId = ws1, GroupId = g1, SessionId = session.Id, Title = "Forces" });
var l0 = await Save(new Lesson { WorkspaceId = ws1, SessionId = session.Id, Title = "Old notes" });
var l2 = await Save(new Lesson { WorkspaceId = ws1, GroupId = g2, Title = "Acids" });

async Task<LessonMaterial> Material(Lesson lesson, string name) => await Save(new LessonMaterial
{
    WorkspaceId = lesson.WorkspaceId, LessonId = lesson.Id, Title = name, FileName = name,
    StoredFileName = name, ContentType = "application/pdf", SizeBytes = 4, IsPublished = true
});

var m1 = await Material(l1, "m1.pdf");
await Material(l1, "shared.pdf");
var bookMaterial = await Material(l1, "book.pdf");
var kept = await Material(l2, "shared.pdf");
await Save(new MaterialVariant
{
    MaterialId = m1.Id, Height = 480, Label = "480p", StoredFileName = "m1-480.mp4", SizeBytes = 4
});
foreach (var name in new[] { "m1.pdf", "shared.pdf", "book.pdf", "m1-480.mp4" })
{
    await Put(DbFileStore.MaterialsArea, ws1, name, "material " + name);
}

var bank = await Save(new QuestionBankItem
{
    WorkspaceId = ws1, LessonId = l1.Id, Number = 1, Type = QuestionType.Written, Text = "Name a force."
});

var homework = await Save(new Assignment
{
    WorkspaceId = ws1, GroupId = g1, Title = "Sheet 1", Instructions = "Solve it.", DueAtUtc = now.AddDays(3),
    MaxScore = 10, IsPublished = true, GoogleFormId = "form-1", GoogleTeacherId = t1
});
var everyone = await Save(new Assignment
{
    WorkspaceId = ws1, Title = "For everyone", DueAtUtc = now.AddDays(3), MaxScore = 10, IsPublished = true
});
await Save(new AssignmentMaterial
{
    WorkspaceId = ws1, AssignmentId = homework.Id, Title = "Sheet", FileName = "sheet.pdf",
    StoredFileName = "sheet.pdf", ContentType = "application/pdf", SizeBytes = 4
});
await Put(DbFileStore.AssignmentsArea, ws1, "sheet.pdf", "the sheet");
var submission = await Save(new HomeworkSubmission
{
    WorkspaceId = ws1, AssignmentId = homework.Id, StudentId = sara1.Id, ResponseText = "Done.",
    SubmittedAtUtc = now.AddDays(-1), Score = 8, GradedAtUtc = now.AddDays(-1), PublishedAtUtc = now.AddDays(-1)
});
var staying = await Save(new HomeworkSubmission
{
    WorkspaceId = ws1, AssignmentId = everyone.Id, StudentId = sami1.Id, ResponseText = "Mine.",
    SubmittedAtUtc = now.AddDays(-1)
});
await Save(new HomeworkSubmissionFile
{
    WorkspaceId = ws1, SubmissionId = submission.Id, FileName = "answer.pdf", StoredFileName = "answer.pdf",
    ContentType = "application/pdf", SizeBytes = 4
});
await Put(DbFileStore.HomeworkArea, ws1, "answer.pdf", "Sara's answer");
await Save(new GradeRevision
{
    WorkspaceId = ws1, HomeworkSubmissionId = submission.Id, OldScore = 7, NewScore = 8, Reason = "Recount",
    ChangedByUserId = t1, ChangedAtUtc = now
});

var quiz = await Save(new Quiz
{
    WorkspaceId = ws1, GroupId = g1, Title = "Quiz 1", AvailableFromUtc = now.AddDays(-2),
    AvailableUntilUtc = now.AddDays(2), DurationMinutes = 30, PassingPercent = 50, IsPublished = true,
    CameraRequired = true
});
await Save(new QuizQuestion
{
    WorkspaceId = ws1, QuizId = quiz.Id, Type = QuestionType.Written, Text = "Name a force.", Points = 10,
    BankItemId = bank.Id, SortOrder = 1
});

QuizAttempt Attempt(int studentId, int number, decimal score) => new()
{
    WorkspaceId = ws1, QuizId = quiz.Id, StudentId = studentId, AttemptNumber = number,
    Status = AttemptStatus.Graded, StartedAtUtc = now.AddHours(-3), SubmittedAtUtc = now.AddHours(-2),
    MaxScore = 10, Score = score, PassingPercent = 50, GradedAtUtc = now.AddHours(-2),
    PublishedAtUtc = now.AddHours(-1), CameraRequired = true
};

var saraAttempt = await Save(Attempt(sara1.Id, 1, 9));
var samiAttempt = await Save(Attempt(sami1.Id, 1, 6));
var recordingIds = new Dictionary<int, int>();
foreach (var attempt in new[] { saraAttempt, samiAttempt })
{
    var recording = await Save(new QuizRecording
    {
        AttemptId = attempt.Id, Key = 1, ContentType = "video/webm", Bytes = 5, DurationMs = 1000,
        StartedAtUtc = now.AddHours(-3), UpdatedAtUtc = now.AddHours(-2)
    });
    recordingIds[attempt.Id] = recording.Id;
    await recordings.WriteAsync(ws1, attempt.Id, recording.Id, "video/webm", 0, Encoding.UTF8.GetBytes("video"));
}

var ebook = await Save(new Ebook
{
    WorkspaceId = ws1, MaterialId = bookMaterial.Id, PageCount = 1, Status = EbookStatus.Ready, IsPublished = true
});
var page = await Save(new EbookPage
{
    EbookId = ebook.Id, PageNumber = 1, ImageName = "page1.png", WidthPx = 100, HeightPx = 100, HasText = true
});
var field = await Save(new EbookField
{
    EbookPageId = page.Id, Kind = EbookFieldKind.Written, X = 0.1, Y = 0.1, Width = 0.5, Height = 0.1,
    Points = 2, Order = 1, AllowUpload = true
});
var exercise = await Save(new EbookAttempt
{
    EbookId = ebook.Id, WorkspaceId = ws1, StudentId = sara1.Id, Status = EbookAttemptStatus.Graded,
    Score = 2, MaxScore = 2, SubmittedAtUtc = now, GradedAtUtc = now
});
await Save(new EbookAnswer
{
    EbookAttemptId = exercise.Id, EbookFieldId = field.Id, Text = "x", PointsAwarded = 2,
    AttachmentKey = DbFileStore.Key(DbFileStore.EbooksArea, ws1, "upload1.jpg"), AttachmentName = "work.jpg",
    AttachmentContentType = "image/jpeg"
});
await Put(DbFileStore.EbooksArea, ws1, "page1.png", "page one");
await Put(DbFileStore.EbooksArea, ws1, "upload1.jpg", "Sara's working");

await Save(new Announcement
{
    WorkspaceId = ws1, GroupId = g1, Title = "Bring a calculator", Body = "Next time.", IsPublished = true,
    PublishedAtUtc = now, CreatedByUserId = t1
});

// -------------------------------------------------------------- isolation

Check(await groupService.GetGroupAsync(t1P, g1) is not null, "A teacher opens their own group");
Check(await lessonService.GetLessonAsync(t1P, l1.Id) is not null, "A teacher opens their own lesson");
Check(await assignmentService.GetAssignmentAsync(t1P, homework.Id) is not null, "A teacher opens their own homework");
Check(await quizService.GetQuizAsync(t1P, quiz.Id) is not null, "A teacher opens their own quiz");
Check(await sessionService.GetSessionAsync(t1P, session.Id) is not null, "A teacher opens their own session");
Check(await submissionService.GetSubmissionsAsync(t1P, homework.Id) is not null,
    "A teacher opens their own submissions");
Check((await studentService.GetStudentAsync(t1P, sara1.Id)) is not null, "A teacher opens their own student");
Check(await recordingService.GetAsync(t1P, saraAttempt.Id) is not null, "A teacher opens their own recording");

foreach (var (who, outsider) in new[]
         {
             ("Another teacher of the organization", t2P), ("Another organization's teacher", tbP),
             ("An independent teacher", indP)
         })
{
    await Hidden(() => groupService.GetGroupAsync(outsider, g1), $"{who} cannot open the group");
    await Hidden(() => lessonService.GetLessonAsync(outsider, l1.Id), $"{who} cannot open the lesson");
    await Hidden(() => assignmentService.GetAssignmentAsync(outsider, homework.Id), $"{who} cannot open the homework");
    await Hidden(() => quizService.GetQuizAsync(outsider, quiz.Id), $"{who} cannot open the quiz");
    await Hidden(() => sessionService.GetSessionAsync(outsider, session.Id), $"{who} cannot open the session");
    await Hidden(() => submissionService.GetSubmissionsAsync(outsider, homework.Id),
        $"{who} cannot open the submissions");
    await Hidden<object?>(async () => await studentService.GetStudentAsync(outsider, sara1.Id),
        $"{who} cannot open the student");
    await Hidden(() => recordingService.GetAsync(outsider, saraAttempt.Id), $"{who} cannot open the recording");
    As(outsider);
    await Hidden(() => performance.GetAsync(g1), $"{who} cannot see the group's performance");
}
await Hidden(() => groupService.GetGroupAsync(t1P, gInd), "An organization's teacher cannot open an independent group");

As(ownerA);
var board = await dashboards.GetAsync();
Check(board.Teachers.Select(t => t.UserId).Order().SequenceEqual(new[] { t1, t2 }.Order()),
    "The dashboard shows only the organization's own teachers");
var onBoard = board.Teachers.Single(t => t.UserId == t1).Groups.Single(g => g.Id == g1);
As(t1P);
var figures = await performance.GetAsync(g1);
Check(figures?.Percent is not null &&
      JsonSerializer.Serialize(onBoard.Performance) == JsonSerializer.Serialize(figures),
    "The organization sees the figures the teacher sees");
As(ownerA);
await Refused(() => dashboards.GetTeacherAsync(tb), 404, "Another organization's teacher is not found");
As(ownerB);
Check((await people.GetAsync()).Teachers.Single().UserId == tb, "Organization B lists only its own people");
await Refused(() => organizationGroups.SetArchivedAsync(g1, true), 404,
    "Organization B cannot archive A's group");
As(mgP);
await Refused(() => money.GetEarningsAsync(null, [], null, null), 403, "No money without the money permission");
await Refused(() => people.CreateAsync(OrganizationMemberKind.Teacher,
    new() { FullName = "No One", Email = "no@a.test" }), 403, "No new people without the people permission");
As(mmP);
await Refused(() => organizationGroups.ChangeTeacherAsync(g1, t2), 403, "No moving without the groups permission");
await Refused(() => notices.PublishAsync(new NewOrganizationNotice { Title = "x", Body = "x" }), 403,
    "No announcements without the announcements permission");

// ----------------------------------------------------------------- money

var paid = await Query(c => c.GroupPayments.AsNoTracking()
    .Where(p => p.Status == GroupPaymentStatus.Paid)
    .Select(p => new { p.GroupId, Net = p.AmountEgp - p.PlatformFeeEgp })
    .ToListAsync());
var t1Net = paid.Where(p => p.GroupId == g1 || p.GroupId == g2).Sum(p => p.Net);
var t2Net = paid.Where(p => p.GroupId == g3).Sum(p => p.Net);
var indNet = paid.Where(p => p.GroupId == gInd).Sum(p => p.Net);

As(t1P);
var seen = await earnings.GetAsync([], null, null);
Check(seen.TotalNetEgp == t1Net && !seen.CanWithdraw && seen.Withdrawal is null,
    "A teacher allowed to sees their groups' earnings, read only");
var wallet = new SaveWithdrawalRequest { Method = "wallet", HolderName = "Tarek", Account = "01012345678" };
await Refused(() => earnings.SaveWithdrawalAsync(wallet), 403, "An organization's teacher cannot withdraw");
await Refused(() => earnings.RequestWithdrawalAsync(), 403, "An organization's teacher cannot ask to be paid");
Check((await join.GetEarningsAsync(t1P, g1)) is not null, "The allowed teacher sees a group's earnings");
Check((await studentService.GetHistoryAsync(t1P, sara1.Id)).Payments.Count == 1,
    "The allowed teacher sees a student's payments");
As(t2P);
await Refused(() => earnings.GetAsync([], null, null), 403, "A teacher not allowed to sees no earnings");
await Hidden(() => join.GetEarningsAsync(t2P, g3), "... nor a group's earnings");
var salma2 = await Profile(ws2, s3);
Check((await studentService.GetHistoryAsync(t2P, salma2.Id)).Payments.Count == 0, "... nor a student's payments");

As(indP);
var own = await earnings.GetAsync([], null, null);
Check(own.CanWithdraw && own.TotalNetEgp == indNet, "An independent teacher's earnings are as before");
await earnings.SaveWithdrawalAsync(wallet);
Check((await earnings.GetAsync([], null, null)).Withdrawal?.Account == "•••• 5678",
    "An independent teacher saves a withdrawal method as before");
Check(!(await contexts.GetMineAsync()).IsMember, "An independent teacher has no organization");

As(ownerA);
var cairo = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");
var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, cairo));
var from = today.AddDays(-7);
var organizationBefore = (await money.GetEarningsAsync(null, [], null, null)).Money;
Check(organizationBefore.TotalNetEgp == t1Net + t2Net && organizationBefore.CanWithdraw,
    "The owner sees all the organization's money and may withdraw it");
var preview = await money.PreviewPayslipAsync(t1, from, today);
Check(preview.BaseNetEgp == t1Net && preview.Payments == 3 && preview.Overlapping.Count == 0,
    "A payslip starts from what the teacher's groups earned");
var first = await money.SendPayslipAsync(new NewPayslip
{
    TeacherUserId = t1, From = from, To = today, Method = PayslipMethod.Percent, Percent = 33.333m
});
var sent = await Query(c => c.Payslips.AsNoTracking().Include(p => p.Lines).SingleAsync(p => p.Id == first));
Check(sent.Percent == 33.33m && sent.AmountEgp == PayslipRules.Share(t1Net, 33.33m) && sent.BaseNetEgp == t1Net &&
      sent.Lines.Sum(l => l.NetEgp) == t1Net, "A percentage payslip is worked out from the database");
await Refused(() => money.SendPayslipAsync(new NewPayslip
{
    TeacherUserId = t1, From = today, To = today, Method = PayslipMethod.Manual, AmountEgp = 10
}), 409, "Days already paid for need confirming");
var second = await money.SendPayslipAsync(new NewPayslip
{
    TeacherUserId = t1, From = today, To = today, Method = PayslipMethod.Manual, AmountEgp = 100.005m,
    AllowOverlap = true, Note = "Bonus"
});
Check((await Query(c => c.Payslips.AsNoTracking().SingleAsync(p => p.Id == second))).AmountEgp == 100.01m,
    "A typed amount is rounded to piastres");
foreach (var percent in new[] { 0m, 100.01m })
{
    await Refused(() => money.SendPayslipAsync(new NewPayslip
    {
        TeacherUserId = t2, From = from, To = today, Percent = percent
    }), 400, $"A percentage of {percent} is refused");
}
await Refused(() => money.SendPayslipAsync(new NewPayslip
{
    TeacherUserId = t2, From = from, To = today.AddDays(1), Percent = 10
}), 400, "Days still to come are refused");
await Refused(() => money.SendPayslipAsync(new NewPayslip
{
    TeacherUserId = tb, From = from, To = today, Percent = 10
}), 404, "No payslip for another organization's teacher");
await money.SendPayslipAsync(new NewPayslip
{
    TeacherUserId = t2, From = from, To = today, Method = PayslipMethod.Percent, Percent = 50
});
await money.SetPayslipPaidAsync(first, true);
await Refused(() => money.CancelPayslipAsync(first), 409, "A paid payslip cannot be cancelled");
await money.CancelPayslipAsync(second);
await Refused(() => money.SetPayslipPaidAsync(second, true), 409, "A cancelled payslip cannot be paid");
var organizationAfter = (await money.GetEarningsAsync(null, [], null, null)).Money;
Check(organizationAfter.AvailableEgp + organizationAfter.OnHoldEgp ==
      organizationBefore.AvailableEgp + organizationBefore.OnHoldEgp &&
      organizationAfter.PaidOutEgp == organizationBefore.PaidOutEgp, "Payslips move no money");
As(mmP);
var managed = (await money.GetEarningsAsync(null, [], null, null)).Money;
Check(!managed.CanWithdraw && managed.Withdrawal is null, "A money manager sees earnings but cannot withdraw");
await Refused(() => money.RequestWithdrawalAsync(), 403, "Only the owner asks for the money");
As(t1P);
var mineSlips = await money.GetMyPayslipsAsync();
Check(mineSlips.ShowsWorking && mineSlips.Payslips.Count == 2 &&
      mineSlips.Payslips.All(p => p.TeacherUserId == t1) &&
      mineSlips.Payslips.Single(p => p.Id == first).BaseNetEgp == t1Net,
    "A teacher sees their own payslips, with the working when allowed");
As(t2P);
var hiddenSlips = await money.GetMyPayslipsAsync();
Check(!hiddenSlips.ShowsWorking && hiddenSlips.Payslips.Single() is
      { BaseNetEgp: null, Percent: null, Method: null, Lines.Count: 0, AmountEgp: > 0 },
    "... and only the amount when not allowed");
As(indP);
await Refused(() => money.GetMyPayslipsAsync(), 403, "An independent teacher has no payslips");

// --------------------------------------------------------- price requests

Task<decimal> Fee(int groupId) => Query(c => c.Groups.Where(g => g.Id == groupId).Select(g => g.JoinFeeEgp).SingleAsync());
Task<GroupPriceRequest> PendingRequest(int groupId) => Query(c => c.GroupPriceRequests.AsNoTracking()
    .SingleAsync(r => r.GroupId == groupId && r.Status == PriceRequestStatus.Pending));
Task<string> Paid() => Query(async c => JsonSerializer.Serialize(new
{
    Payments = await c.GroupPayments.OrderBy(p => p.Id).Select(p => new { p.Id, p.AmountEgp }).ToListAsync(),
    Periods = await c.GroupMembers.OrderBy(m => m.Id).Select(m => new { m.Id, m.PaidUntilUtc }).ToListAsync()
}));

var paidBefore = await Paid();
As(ownerA);
await prices.RequestAsync(g1, new NewPriceRequest { FeeEgp = 500, Note = "Rent went up" });
await Refused(() => prices.RequestAsync(g1, new NewPriceRequest { FeeEgp = 600 }), 409,
    "One open price request for a group");
await Refused(() => prices.RequestAsync(gb, new NewPriceRequest { FeeEgp = 600 }), 404,
    "No price request for another organization's group");
var asked = await PendingRequest(g1);
As(t2P);
await Refused(() => prices.AnswerAsync(asked.Id, true, null), 404, "Only the group's teacher answers");
As(t1P);
Check((await prices.GetForGroupAsync(g1)) is { RequestedFeeEgp: 500 } &&
      (await prices.GetGroupsAwaitingMeAsync()).SequenceEqual([g1]), "The teacher sees the request");
await prices.AnswerAsync(asked.Id, false, "Not now");
Check(await Fee(g1) == 400 &&
      (await Query(c => c.GroupPriceRequests.AsNoTracking().SingleAsync(r => r.Id == asked.Id))).Status ==
      PriceRequestStatus.Rejected, "Rejecting changes nothing");
await Refused(() => prices.AnswerAsync(asked.Id, true, null), 409, "A request is answered once");
As(ownerA);
await prices.RequestAsync(g1, new NewPriceRequest { FeeEgp = 450 });
var again = await PendingRequest(g1);
As(t1P);
await prices.AnswerAsync(again.Id, true, null);
Check(await Fee(g1) == 450 &&
      (await Query(c => c.GroupPriceRequests.AsNoTracking().SingleAsync(r => r.Id == again.Id))).Status ==
      PriceRequestStatus.Accepted, "Accepting changes the fee");
Check(await Paid() == paidBefore, "What was already paid stays as it was");
// Still waiting when the group moves.
As(ownerA);
await prices.RequestAsync(g1, new NewPriceRequest { FeeEgp = 480 });
var waiting = await PendingRequest(g1);

// ---------------------------------------------------------- announcements

async Task Publish(string title, string? teacher, int? group, bool families)
{
    As(ownerA);
    await notices.PublishAsync(new NewOrganizationNotice
    {
        Title = title, Body = "Body of " + title, TeacherUserId = teacher, GroupId = group, IncludeFamilies = families
    });
}

await Publish("N1", null, null, false);
await Publish("N2", null, null, true);
await Publish("N3", t1, null, false);
await Publish("N4", t1, null, true);
await Publish("N5", null, g2, false);
await Publish("N6", null, g2, true);
await Publish("N7", null, g3, true);
await Publish("N8", null, g1, true);

var readers = new List<(string Name, string Id, ClaimsPrincipal User, string Expected)>
{
    ("The owner", "owner", ownerA, "N1 N2 N3 N4 N5 N6 N7 N8"),
    ("A manager without announcements", mg, mgP, "N1 N2"),
    ("Another such manager", mm, mmP, "N1 N2"),
    ("The first teacher", t1, t1P, "N1 N2 N3 N4 N5 N6 N8"),
    ("The second teacher", t2, t2P, "N1 N2 N7"),
    ("The assistant", aa, aaP, "N1 N2 N3 N4 N8"),
    ("A student of one group", s1, s1P, "N2 N4 N8"),
    ("A student of two groups", s2, s2P, "N2 N4 N6 N8"),
    ("The other teacher's student", s3, s3P, "N2 N7"),
    ("The parent", p1, p1P, "N2 N4 N8"),
    ("Organization B's owner", "ownerB", ownerB, ""),
    ("Organization B's teacher", tb, tbP, ""),
    ("An independent teacher", ind, indP, "")
};

async Task<string> Read(ClaimsPrincipal user)
{
    As(user);
    return string.Join(' ', (await notices.GetMyNoticesAsync()).Select(n => n.Title).Order(StringComparer.Ordinal));
}

foreach (var reader in readers)
{
    var got = await Read(reader.User);
    Check(got == reader.Expected, $"{reader.Name} reads exactly [{reader.Expected}], got [{got}]");
}

As(s1P);
var feed = (await latest.GetLatestAsync(20)).Select(a => a.Title).ToList();
Check(new[] { "N2", "N4", "N8" }.All(feed.Contains) && !feed.Contains("N6") && !feed.Contains("N7"),
    "A student's latest announcements include the organization's");

var scopes = Get<IServiceScopeFactory>();
await NotificationScheduleService.RunOnceAsync(scopes, DateTime.UtcNow, heavy: false);
await NotificationScheduleService.RunOnceAsync(scopes, DateTime.UtcNow.AddMinutes(2), heavy: false);
var told = await Query(c => c.Notifications.AsNoTracking()
    .Where(n => n.LinkUrl != null && n.LinkUrl.StartsWith("/organization-notices/"))
    .Select(n => new { n.RecipientUserId, n.Title })
    .ToListAsync());
foreach (var reader in readers.Where(r => r.Id != "owner" && r.Id != "ownerB"))
{
    var got = string.Join(' ', told.Where(n => n.RecipientUserId == reader.Id)
        .Select(n => n.Title.Split(": ").Last()).Order(StringComparer.Ordinal));
    Check(got == reader.Expected, $"{reader.Name} is told once about each of [{reader.Expected}], got [{got}]");
}
Check(told.Count == readers.Where(r => r.Id != "owner").Sum(r => r.Expected.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length),
    "Nobody else is told, the sender included");

// --------------------------------------------------- moving a group: refusals

As(ownerA);
await Refused(() => organizationGroups.ChangeTeacherAsync(g1, t1), 400, "The group's own teacher is refused");
await Refused(() => organizationGroups.ChangeTeacherAsync(g1, tb), 404, "Another organization's teacher is refused");
await Refused(() => organizationGroups.ChangeTeacherAsync(gb, t2), 404, "Another organization's group is refused");
await Refused(() => organizationGroups.ChangeTeacherAsync(gInd, t2), 404, "An independent group is refused");

var live = await Save(new QuizAttempt
{
    WorkspaceId = ws1, QuizId = quiz.Id, StudentId = sami1.Id, AttemptNumber = 2,
    Status = AttemptStatus.InProgress, StartedAtUtc = DateTime.UtcNow, MaxScore = 10, PassingPercent = 50
});
await Refused(() => organizationGroups.ChangeTeacherAsync(g1, t2), 409, "No move while a quiz is being taken");
await Query(c => c.QuizAttempts.Where(a => a.Id == live.Id).ExecuteDeleteAsync());
var ending = await Save(new QuizAttempt
{
    WorkspaceId = ws1, QuizId = quiz.Id, StudentId = sami1.Id, AttemptNumber = 3, Status = AttemptStatus.Graded,
    StartedAtUtc = DateTime.UtcNow.AddMinutes(-10), SubmittedAtUtc = DateTime.UtcNow, MaxScore = 10, Score = 1,
    PassingPercent = 50, CameraRequired = true
});
await Refused(() => organizationGroups.ChangeTeacherAsync(g1, t2), 409, "No move while a recording may still arrive");
await Query(c => c.QuizAttempts.Where(a => a.Id == ending.Id).ExecuteDeleteAsync());
await Query(c => c.Ebooks.Where(e => e.Id == ebook.Id)
    .ExecuteUpdateAsync(set => set.SetProperty(e => e.Status, EbookStatus.Processing)));
await Refused(() => organizationGroups.ChangeTeacherAsync(g1, t2), 409, "No move while an ebook is being prepared");
await Query(c => c.Ebooks.Where(e => e.Id == ebook.Id)
    .ExecuteUpdateAsync(set => set.SetProperty(e => e.Status, EbookStatus.Ready)));

// A failure after most of the work is saved: the files cannot be re-keyed.
await db.Database.ExecuteSqlRawAsync(
    "CREATE TRIGGER BlockFiles ON StoredFiles AFTER INSERT, UPDATE AS THROW 50000, 'blocked by the test', 1;");
var untouched = await Snapshot();
await Refused(() => organizationGroups.ChangeTeacherAsync(g1, t2), 409, "A move that fails says so");
Check(await Snapshot() == untouched, "A failed move changes nothing");
await db.Database.ExecuteSqlRawAsync("DROP TRIGGER BlockFiles;");

// And one while the recordings are being copied, after the files moved.
var blocker = Path.Combine(recordingRoot, ws2.ToString(), samiAttempt.Id.ToString());
Directory.CreateDirectory(Path.GetDirectoryName(blocker)!);
await File.WriteAllTextAsync(blocker, "in the way");
untouched = await Snapshot();
await Refused(() => organizationGroups.ChangeTeacherAsync(g1, t2), 409, "A failing recording copy stops the move");
Check(await Snapshot() == untouched, "... and leaves no copy behind");
File.Delete(blocker);

// ------------------------------------------------------------- the move

Check(await studentWork.GetLessonAsync(s1P, l1.Id) is not null &&
      await studentWork.GetHomeworkAsync(s1P, homework.Id) is not null &&
      await studentWork.GetQuizAsync(s1P, quiz.Id) is not null &&
      await studentWork.GetAttemptAsync(s1P, saraAttempt.Id) is not null,
    "Before the move the student opens the work");

As(ownerA);
await organizationGroups.ChangeTeacherAsync(g1, t2);

var group = await Query(c => c.Groups.AsNoTracking().SingleAsync(g => g.Id == g1));
Check(group.WorkspaceId == ws2 && group.OwnerUserId == t2, "The group belongs to the new teacher");
Check(group.SubjectId == physics2.Id && group.TermId is null,
    "It keeps the subject of the same name, and drops a term the new teacher lacks");

var members = await Query(c => c.GroupMembers.AsNoTracking().Where(m => m.GroupId == g1).ToListAsync());
Check(members.Single(m => m.Role == GroupRole.Teacher).UserId == t2, "The new teacher is the group's only teacher");
Check(members.Single(m => m.UserId == aa).Status == GroupMemberStatus.Removed, "The assistant is taken off");
Check(members.Count(m => m.Role == GroupRole.Student && m.Status == GroupMemberStatus.Active) == 2,
    "The students stay in the group");

var moved = await Query(async c => new[]
{
    await c.ClassSessions.CountAsync(x => x.Id == session.Id && x.WorkspaceId == ws2),
    await c.Lessons.CountAsync(x => (x.Id == l1.Id || x.Id == l0.Id) && x.WorkspaceId == ws2),
    await c.LessonMaterials.CountAsync(x => x.LessonId == l1.Id && x.WorkspaceId == ws2),
    await c.QuestionBankItems.CountAsync(x => x.Id == bank.Id && x.WorkspaceId == ws2),
    await c.Assignments.CountAsync(x => x.Id == homework.Id && x.WorkspaceId == ws2),
    await c.AssignmentMaterials.CountAsync(x => x.AssignmentId == homework.Id && x.WorkspaceId == ws2),
    await c.HomeworkSubmissions.CountAsync(x => x.Id == submission.Id && x.WorkspaceId == ws2),
    await c.HomeworkSubmissionFiles.CountAsync(x => x.SubmissionId == submission.Id && x.WorkspaceId == ws2),
    await c.Quizzes.CountAsync(x => x.Id == quiz.Id && x.WorkspaceId == ws2),
    await c.QuizQuestions.CountAsync(x => x.QuizId == quiz.Id && x.WorkspaceId == ws2),
    await c.QuizAttempts.CountAsync(x => x.QuizId == quiz.Id && x.WorkspaceId == ws2),
    await c.AttendanceRecords.CountAsync(x => x.SessionId == session.Id && x.WorkspaceId == ws2),
    await c.Ebooks.CountAsync(x => x.Id == ebook.Id && x.WorkspaceId == ws2),
    await c.EbookAttempts.CountAsync(x => x.Id == exercise.Id && x.WorkspaceId == ws2),
    await c.GradeRevisions.CountAsync(x => x.HomeworkSubmissionId == submission.Id && x.WorkspaceId == ws2),
    await c.Announcements.CountAsync(x => x.GroupId == g1 && x.WorkspaceId == ws2)
});
Check(moved.SequenceEqual([1, 2, 3, 1, 1, 1, 1, 1, 1, 1, 2, 3, 1, 1, 1, 1]),
    "All the group's work moved: " + string.Join(",", moved));
Check(await Query(c => c.QuizQuestions.AnyAsync(q => q.QuizId == quiz.Id && q.BankItemId == bank.Id)),
    "A quiz question stays linked to its bank question");
Check(await Query(c => c.Assignments.AnyAsync(a => a.Id == homework.Id && a.GoogleFormId == null &&
                                                  a.GoogleTeacherId == null)),
    "The Google Form is unlinked");
Check(await Query(c => c.Assignments.AnyAsync(a => a.Id == everyone.Id && a.WorkspaceId == ws1)) &&
      await Query(c => c.HomeworkSubmissions.AnyAsync(s => s.Id == staying.Id && s.WorkspaceId == ws1 &&
                                                          s.StudentId == sami1.Id)) &&
      await Query(c => c.Lessons.AnyAsync(l => l.Id == l2.Id && l.WorkspaceId == ws1)) &&
      await Query(c => c.LessonMaterials.AnyAsync(m => m.Id == kept.Id && m.WorkspaceId == ws1)),
    "Work for all students and other groups stays");

var sara2 = await Profile(ws2, s1);
var sami2 = await Profile(ws2, s2);
Check(sara2.StudentCode != sara1.StudentCode && sami2.StudentCode == sami1.StudentCode,
    "Students keep their code unless it is taken");
Check(await Query(c => c.HomeworkSubmissions.AnyAsync(s => s.Id == submission.Id && s.StudentId == sara2.Id)) &&
      await Query(c => c.QuizAttempts.AnyAsync(a => a.Id == saraAttempt.Id && a.StudentId == sara2.Id)) &&
      await Query(c => c.QuizAttempts.AnyAsync(a => a.Id == samiAttempt.Id && a.StudentId == sami2.Id)) &&
      await Query(c => c.EbookAttempts.AnyAsync(a => a.Id == exercise.Id && a.StudentId == sara2.Id)) &&
      await Query(c => c.AttendanceRecords.AnyAsync(r => r.SessionId == session.Id && r.StudentId == sara2.Id)),
    "The work points at the students' new profiles");
Check(await Query(c => c.AttendanceRecords.AnyAsync(r => r.SessionId == session.Id && r.StudentId == walkIn2.Id)),
    "A student without an account is matched by email");
Check((await Query(c => c.Students.AsNoTracking().SingleAsync(s => s.Id == sara1.Id))).IsArchived &&
      !(await Query(c => c.Students.AsNoTracking().SingleAsync(s => s.Id == sami1.Id))).IsArchived,
    "An old profile is archived only when nothing of theirs stays");
Check(await Query(c => c.WorkspaceMembers.CountAsync(m => m.WorkspaceId == ws2 && m.IsActive &&
                                                          (m.UserId == s1 || m.UserId == s2 || m.UserId == p1))) == 3,
    "Students and the parent are members of the new teacher's workspace");

Check(await Query(c => c.GroupPayments.Where(p => p.GroupId == g1).AllAsync(p => p.TeacherUserId == t1)) &&
      await Query(c => c.GroupPayments.Where(p => p.GroupId != g1).AllAsync(p => p.TeacherUserId == null)),
    "Payments made before stay the earlier teacher's");
Check((await Query(c => c.GroupPriceRequests.AsNoTracking().SingleAsync(r => r.Id == waiting.Id))).Status ==
      PriceRequestStatus.Cancelled, "A waiting price request is cancelled");

Check(Text(DbFileStore.MaterialsArea, ws2, "m1.pdf") == "material m1.pdf" &&
      Text(DbFileStore.MaterialsArea, ws1, "m1.pdf") is null &&
      Text(DbFileStore.MaterialsArea, ws2, "book.pdf") is not null &&
      Text(DbFileStore.MaterialsArea, ws2, "m1-480.mp4") is not null &&
      Text(DbFileStore.AssignmentsArea, ws2, "sheet.pdf") == "the sheet" &&
      Text(DbFileStore.HomeworkArea, ws2, "answer.pdf") == "Sara's answer" &&
      Text(DbFileStore.EbooksArea, ws2, "page1.png") == "page one" &&
      Text(DbFileStore.EbooksArea, ws1, "page1.png") is null,
    "The files follow their work");
Check(Text(DbFileStore.MaterialsArea, ws2, "shared.pdf") == "material shared.pdf" &&
      Text(DbFileStore.MaterialsArea, ws1, "shared.pdf") == "material shared.pdf",
    "A file another group still uses is copied");
var answer = await Query(c => c.EbookAnswers.AsNoTracking().SingleAsync(a => a.EbookAttemptId == exercise.Id));
Check(answer.AttachmentKey == DbFileStore.Key(DbFileStore.EbooksArea, ws2, "upload1.jpg") &&
      Text(DbFileStore.EbooksArea, ws2, "upload1.jpg") == "Sara's working",
    "A student's upload is found under its new name");
Check(RecordingsOnDisk().All(f => f.StartsWith(ws2 + "/")) && RecordingsOnDisk().Length == 2,
    "The camera recordings moved on disk");

Check(await Query(c => c.Notifications.CountAsync(n => n.RecipientUserId == t2 && n.Title == "Group given to you")) == 1 &&
      await Query(c => c.Notifications.CountAsync(n => n.RecipientUserId == t1 && n.Title == "Group moved")) == 1,
    "Both teachers are told");
Check(await Query(c => c.WorkspaceAuditEntries.CountAsync(a => a.Action == "group.handover")) == 2 &&
      await Query(c => c.OrganizationAuditEntries.CountAsync(a => a.Action == "group.teacher")) == 1,
    "The move is in the change history");

// ------------------------------------------------------------ after the move

Check(await groupService.GetGroupAsync(t2P, g1) is not null &&
      await lessonService.GetLessonAsync(t2P, l1.Id) is not null &&
      await assignmentService.GetAssignmentAsync(t2P, homework.Id) is not null &&
      await quizService.GetQuizAsync(t2P, quiz.Id) is not null &&
      await sessionService.GetSessionAsync(t2P, session.Id) is not null &&
      await submissionService.GetSubmissionsAsync(t2P, homework.Id) is not null &&
      await studentService.GetStudentAsync(t2P, sara2.Id) is not null &&
      await recordingService.GetAsync(t2P, saraAttempt.Id) is not null,
    "The new teacher opens the group's work");
var recorded = await recordingService.OpenAsync(t2P, saraAttempt.Id, recordingIds[saraAttempt.Id]);
Check(recorded is not null, "... and plays a recording");
if (recorded is { } video) await video.Content.DisposeAsync();

await Hidden(() => groupService.GetGroupAsync(t1P, g1), "The old teacher no longer opens the group");
await Hidden(() => lessonService.GetLessonAsync(t1P, l1.Id), "... nor its lessons");
await Hidden(() => assignmentService.GetAssignmentAsync(t1P, homework.Id), "... nor its homework");
await Hidden(() => quizService.GetQuizAsync(t1P, quiz.Id), "... nor its quizzes");
await Hidden(() => submissionService.GetSubmissionsAsync(t1P, homework.Id), "... nor its submissions");
await Hidden(() => recordingService.GetAsync(t1P, saraAttempt.Id), "... nor its recordings");
await Hidden(() => groupService.GetGroupAsync(aaP, g1), "The old teacher's assistant is out");

Check(await studentWork.GetLessonAsync(s1P, l1.Id) is not null &&
      await studentWork.GetHomeworkAsync(s1P, homework.Id) is not null &&
      await studentWork.GetQuizAsync(s1P, quiz.Id) is not null &&
      await studentWork.GetAttemptAsync(s1P, saraAttempt.Id) is not null,
    "The student still opens the same work");

As(t2P);
var carried = await performance.GetAsync(g1);
Check(JsonSerializer.Serialize(carried) == JsonSerializer.Serialize(figures),
    "The group's performance figures are unchanged");

As(ownerA);
var byFirst = await money.GetEarningsAsync(t1, [], null, null);
var bySecond = await money.GetEarningsAsync(t2, [], null, null);
Check(byFirst.Money.TotalNetEgp == t1Net && bySecond.Money.TotalNetEgp == t2Net,
    "The organization's earnings by teacher still credit who taught then");
As(t1P);
Check((await earnings.GetAsync([], null, null)).TotalNetEgp == t1Net, "... and so does the teacher's own view");
await Save(new GroupPayment
{
    GroupId = g1, StudentUserId = s1, Kind = GroupPaymentKind.Renewal, Status = GroupPaymentStatus.Paid,
    AmountEgp = 450, PlatformFeeEgp = 45, PaidAtUtc = DateTime.UtcNow
});
As(ownerA);
Check((await money.GetEarningsAsync(t2, [], null, null)).Money.TotalNetEgp == t2Net + 405 &&
      (await money.GetEarningsAsync(t1, [], null, null)).Money.TotalNetEgp == t1Net,
    "A new renewal counts for the new teacher");

Check(await Read(t1P) == "N1 N2 N3 N4 N5 N6", "A group's announcements leave the old teacher");
Check(await Read(t2P) == "N1 N2 N7 N8", "... and reach the new one");
Check(await Read(aaP) == "N1 N2", "... and leave the old assistant");
Check(await Read(s1P) == "N2 N8", "The student reads what the group gets now");

// ---------------------------------------------------------------- switching off

As(ownerA);
await people.SetActiveAsync(mg, false);
As(mgP);
await Refused(() => organizationGroups.ChangeTeacherAsync(g1, t1), 403, "A disabled manager is refused at once");

Task<string?> Stamp(string userId) =>
    Query(c => c.Users.Where(u => u.Id == userId).Select(u => u.SecurityStamp).SingleAsync());
async Task<bool> SwitchedOff(string userId)
{
    await using var context = factory.CreateDbContext();
    return await OrganizationAccess.IsSwitchedOffAsync(context, userId);
}

await Join(s3P, gb);
var (stampB, stampA) = (await Stamp(tb), await Stamp(t1));
await using (var context = factory.CreateDbContext())
{
    await OrganizationAccess.SetActiveAsync(context, orgB, false);
}
As(ownerB);
await Refused(() => dashboards.GetAsync(), 403, "A switched off organization is refused");
Check(!(await WorkspaceOf(tb)).IsActive && (await WorkspaceOf(t1)).IsActive,
    "Only its own workspaces go off with it");
await Hidden(() => groupService.GetGroupAsync(tbP, gb), "Its teachers are shut out of their groups");
Check((await groupService.GetMyGroupsAsync(tbP)).Count == 0, "... and their group list is empty");
await Hidden(() => groupService.SetArchivedAsync(tbP, gb, true), "... and they change nothing");
await Hidden(() => join.GetEarningsAsync(tbP, gb), "... nor see its money");
As(tbP);
await Hidden(() => performance.GetAsync(gb), "... nor its performance");
Check(await SwitchedOff(tb) && !await SwitchedOff(t1) && !await SwitchedOff(s3),
    "Its staff are kept from signing in, nobody else");
Check(await Stamp(tb) != stampB && await Stamp(t1) == stampA, "Open sessions of its staff end");
Check((await groupService.GetGroupAsync(s3P, gb)) is not null, "Its students keep what they paid for");
var gbToken = await Query(c => c.Groups.Where(g => g.Id == gb).Select(g => g.JoinToken).SingleAsync());
await Hidden(() => join.JoinAsync(s1P, gbToken), "Nobody can join or pay its groups");
await using (var context = factory.CreateDbContext())
{
    await OrganizationAccess.SetActiveAsync(context, orgB, true);
}
Check((await WorkspaceOf(tb)).IsActive && (await groupService.GetGroupAsync(tbP, gb)) is not null &&
      !await SwitchedOff(tb), "Switching it on again reopens them");

// ------------------------------------------------------------ and back again

As(ownerA);
await organizationGroups.ChangeTeacherAsync(g1, t1);
Check(await groupService.GetGroupAsync(t1P, g1) is not null &&
      await lessonService.GetLessonAsync(t1P, l1.Id) is not null &&
      await submissionService.GetSubmissionsAsync(t1P, homework.Id) is not null &&
      await recordingService.GetAsync(t1P, saraAttempt.Id) is not null,
    "Given back, the first teacher opens the work again");
await Hidden(() => groupService.GetGroupAsync(t2P, g1), "... and the second no longer does");
var returned = await Profile(ws1, s1);
Check(returned.Id == sara1.Id && !returned.IsArchived && returned.StudentCode == sara1.StudentCode &&
      await Query(c => c.HomeworkSubmissions.AnyAsync(s => s.Id == submission.Id && s.StudentId == sara1.Id)),
    "A student gets their old profile back");
Check(Text(DbFileStore.MaterialsArea, ws1, "m1.pdf") == "material m1.pdf" &&
      Text(DbFileStore.MaterialsArea, ws1, "shared.pdf") == "material shared.pdf" &&
      Text(DbFileStore.HomeworkArea, ws1, "answer.pdf") == "Sara's answer" &&
      Text(DbFileStore.EbooksArea, ws1, "upload1.jpg") == "Sara's working" &&
      RecordingsOnDisk().All(f => f.StartsWith(ws1 + "/")),
    "The files come back");
Check(await Query(c => c.GroupPayments.CountAsync(p => p.GroupId == g1 && p.TeacherUserId == t2)) == 1 &&
      (await money.GetEarningsAsync(t2, [], null, null)).Money.TotalNetEgp == t2Net + 405,
    "What was paid meanwhile stays the second teacher's");

// --------------------------------------------- no table is left unaccounted

var tables = db.Model.GetEntityTypes()
    .Where(t => t.FindProperty("WorkspaceId") is not null)
    .Select(t => t.ClrType)
    .ToList();
var listed = GroupHandoverService.Moves.Concat(GroupHandoverService.Stays).ToList();
var missing = tables.Except(listed).Select(t => t.Name).ToList();
Check(missing.Count == 0, "Every table with a workspace moves or stays: " + string.Join(", ", missing));
Check(listed.Distinct().Count() == listed.Count && !listed.Except(tables).Any(),
    "No table is listed twice or without a workspace");

await db.Database.EnsureDeletedAsync();
try { Directory.Delete(root, recursive: true); }
catch (IOException) { }
Console.WriteLine($"All {passed} organization checks passed.");
return 0;

// ------------------------------------------------------------- test doubles

sealed class TestAuth : AuthenticationStateProvider
{
    public ClaimsPrincipal User { get; set; } = new(new ClaimsIdentity());

    public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
        Task.FromResult(new AuthenticationState(User));
}

sealed class TestEnvironment(string root) : IWebHostEnvironment
{
    public string EnvironmentName { get; set; } = "Development";
    public string ApplicationName { get; set; } = "OrganizationSmoke";
    public string ContentRootPath { get; set; } = root;
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    public string WebRootPath { get; set; } = root;
    public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
}
