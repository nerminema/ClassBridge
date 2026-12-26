// QR attendance on lessons: who sees a code, what a scan records, how the
// video code unlocks, and reading a video's length. Runs in memory.
// Video files given as arguments are only measured and printed.
using System.Buffers.Binary;
using System.Security.Claims;
using System.Text;
using ClassBridge.Client.Contracts;
using ClassBridge.Configuration;
using ClassBridge.Data;
using ClassBridge.Models;
using ClassBridge.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

foreach (var path in args)
{
    await using var sample = File.OpenRead(path);
    Console.WriteLine($"LENGTH {Path.GetFileName(path)}: {VideoLength.ReadSeconds(sample)} s");
}

var passed = 0;

void Check(bool valid, string name)
{
    if (!valid) throw new Exception("FAIL " + name);
    passed++;
    Console.WriteLine("PASS " + name);
}

async Task Refused(Func<Task> action, string name)
{
    try { await action(); }
    catch (UnauthorizedAccessException) { Check(true, name); return; }
    Check(false, name);
}

static ClaimsPrincipal Account(string id, string role) => new(new ClaimsIdentity([
    new Claim(ClaimTypes.NameIdentifier, id), new Claim(ClaimTypes.Role, role)], "Test"));

// ------------------------------------------------------------ set-up

var services = new ServiceCollection().AddLogging();
services.AddDbContextFactory<ApplicationDbContext>(o => o.UseInMemoryDatabase("lesson-attendance"));
services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
services.AddSingleton(new DbFileStore("Server=not-used"));
services.AddSingleton(sp => new NotificationService(
    sp.GetRequiredService<IDbContextFactory<ApplicationDbContext>>(), null!,
    Options.Create(new EmailSettings { Enabled = false })));
services.AddSingleton<AttendanceService>();
services.AddSingleton<LessonAttendanceService>();
await using var provider = services.BuildServiceProvider();

var factory = provider.GetRequiredService<IDbContextFactory<ApplicationDbContext>>();
var service = provider.GetRequiredService<LessonAttendanceService>();
var register = provider.GetRequiredService<AttendanceService>();

const string Base = "https://school.test/";
var now = DateTime.UtcNow;
int noVideo, video, unreadable, noGroup, groupId;

await using (var db = factory.CreateDbContext())
{
    foreach (var id in new[] { "t1", "t2", "a1", "a2", "s1", "s2", "s3" })
        db.Users.Add(new ApplicationUser { Id = id, UserName = id, FullName = "Name " + id });

    var school = new Workspace { Name = "One", OwnerUserId = "t1", Members = [new WorkspaceMember { UserId = "t1" }] };
    var other = new Workspace { Name = "Two", OwnerUserId = "t2", Members = [new WorkspaceMember { UserId = "t2" }] };
    db.Workspaces.AddRange(school, other);
    await db.SaveChangesAsync();

    var group = new Group { WorkspaceId = school.Id, OwnerUserId = "t1", Name = "Physics", JoinToken = "p" };
    db.Groups.Add(group);
    await db.SaveChangesAsync();
    groupId = group.Id;

    GroupMember Member(string user, GroupRole role, DateTime? paid = null, AttendanceAccess level = AttendanceAccess.Correct) =>
        new() { GroupId = group.Id, UserId = user, Role = role, Status = GroupMemberStatus.Active, PaidUntilUtc = paid, AttendanceLevel = level };

    db.GroupMembers.AddRange(
        Member("a1", GroupRole.Assistant, level: AttendanceAccess.Mark),
        Member("a2", GroupRole.Assistant, level: AttendanceAccess.View),
        Member("s1", GroupRole.Student, now.AddDays(30)),
        // Lapsed: still in the group, no longer paid up.
        Member("s2", GroupRole.Student, now.AddDays(-1)));

    foreach (var user in new[] { "s1", "s2", "s3" })
        db.Students.Add(new Student { WorkspaceId = school.Id, UserId = user, FullName = "Name " + user, StudentCode = user });

    Lesson NewLesson(string title, int? inGroup) => new() { WorkspaceId = school.Id, GroupId = inGroup, Title = title };
    var plain = NewLesson("Waves " + new string('x', 180), group.Id);
    var filmed = NewLesson("Optics", group.Id);
    var broken = NewLesson("Heat", group.Id);
    var loose = NewLesson("Loose", null);
    db.Lessons.AddRange(plain, filmed, broken, loose);
    await db.SaveChangesAsync();

    LessonMaterial Film(Lesson lesson, int seconds) => new()
    {
        WorkspaceId = school.Id, LessonId = lesson.Id, Title = "Film", FileName = "film.mp4",
        ContentType = "video/mp4", StoredFileName = "film.mp4", IsPublished = true, DurationSeconds = seconds
    };
    db.LessonMaterials.AddRange(Film(filmed, 40), Film(broken, 0));
    await db.SaveChangesAsync();

    (noVideo, video, unreadable, noGroup) = (plain.Id, filmed.Id, broken.Id, loose.Id);
}

var teacher = Account("t1", AppRoles.Teacher);
var stranger = Account("t2", AppRoles.Teacher);
var marker = Account("a1", AppRoles.Assistant);
var viewer = Account("a2", AppRoles.Assistant);
var student = Account("s1", AppRoles.Student);
var lapsed = Account("s2", AppRoles.Student);
var outsider = Account("s3", AppRoles.Student);

static string CodeOf(string link) => Uri.UnescapeDataString(link[(link.IndexOf('=') + 1)..]);

// ------------------------------------------------------------ the class code

var sheet = await service.GetSheetAsync(teacher, noVideo, Base);
Check(sheet is { HasGroup: true, HasVideo: false, Problem: null, StudentCount: 2 }, "Teacher opens a lesson without video");
Check(sheet!.Link!.StartsWith(Base + "attend?c=") && sheet.CodeSvg!.Contains("<svg"), "Teacher gets a class code");
Check((await service.GetSheetAsync(marker, noVideo, Base))?.CodeSvg is not null, "Assistant who marks gets the code");
Check(await service.GetSheetAsync(viewer, noVideo, Base) is { CodeSvg: null, Link: null }, "Assistant who only views gets no code");
Check(await service.GetSheetAsync(stranger, noVideo, Base) is null, "Another teacher gets nothing");
await Refused(() => service.GetSheetAsync(student, noVideo, Base), "A student never gets the class code");
Check(await service.GetSheetAsync(teacher, noGroup, Base) is { HasGroup: false, CodeSvg: null }, "A lesson without a group has no code");
await using (var db = factory.CreateDbContext())
    Check(!await db.ClassSessions.AnyAsync(), "Showing a code creates no class");

var classCode = CodeOf(sheet.Link);
Check(service.ReadClassCode(classCode) == noVideo, "The code names its lesson");
Check(service.ReadClassCode(classCode[..^4] + "AAAA") is null, "A changed code is refused");
Check(service.ReadWatchCode(classCode) is null, "A class code is not a video code");

var pass = service.CreateSignInPass(noVideo, "browser-one");
Check(service.ReadSignInPass(pass, "browser-one") == noVideo, "Sign-in pass works in its browser");
Check(service.ReadSignInPass(pass, "browser-two") is null && service.ReadSignInPass(pass, null) is null,
    "Sign-in pass is useless elsewhere");
Check(service.ReadClassCode(pass) is null, "A pass is not a class code");

var first = await service.ScanInClassAsync(student, noVideo);
Check(first is { Marked: true, Message: "You are marked present." }, "Student scans in class");
Check(await service.ScanInClassAsync(student, noVideo) is { Marked: true, Message: "Your attendance was already recorded." },
    "A second scan changes nothing");
Check(await service.ScanInClassAsync(lapsed, noVideo) is { Marked: true }, "A lapsed student who is in class is still marked");
Check(await service.ScanInClassAsync(outsider, noVideo) is { Marked: false }, "A student of another group is not marked");
await Refused(() => service.ScanInClassAsync(teacher, noVideo), "Only a student account can scan");

await using (var db = factory.CreateDbContext())
{
    var session = await db.ClassSessions.SingleAsync();
    Check(session.AttendanceForLessonId == noVideo && session.GroupId == groupId && session.Title.Length == 150,
        "One attendance class is made for the lesson");
    var records = await db.AttendanceRecords.ToListAsync();
    Check(records.Count == 2 && records.All(r => r.Status == AttendanceStatus.Present &&
        r.Method == AttendanceMethod.ClassroomQr && r.SessionId == session.Id), "Scans are ordinary Present marks");
}

sheet = await service.GetSheetAsync(teacher, noVideo, Base);
Check(sheet!.Marks.Count == 2 && sheet.Marks.All(m => m.Method == AttendanceMethod.ClassroomQr), "The teacher sees who scanned");

var listed = await register.GetSessionsAsync(teacher, null, null, null);
Check(listed.Single() is { IsLessonAttendance: true, MarkedCount: 2 }, "The attendance screen lists it as a lesson");

// Staff marked an absence; the student then scans.
Task<AttendanceRecord> MarkOfS1(ApplicationDbContext db) => db.AttendanceRecords.FirstAsync(r =>
    db.Students.Any(s => s.Id == r.StudentId && s.UserId == "s1"));

await using (var db = factory.CreateDbContext())
{
    var record = await MarkOfS1(db);
    record.Status = AttendanceStatus.Absent;
    record.Method = AttendanceMethod.Staff;
    await db.SaveChangesAsync();
}
await service.ScanInClassAsync(student, noVideo);
await using (var db = factory.CreateDbContext())
{
    var record = await MarkOfS1(db);
    Check(record is { Status: AttendanceStatus.Present, Method: AttendanceMethod.ClassroomQr } &&
          await db.AttendanceChanges.AnyAsync(c => c.RecordId == record.Id && c.Reason == "Scanned the lesson code"),
        "A scan turns an absence into Present and logs it");
    record.Status = AttendanceStatus.Excused;
    await db.SaveChangesAsync();
}
await service.ScanInClassAsync(student, noVideo);
await using (var db = factory.CreateDbContext())
    Check((await MarkOfS1(db)).Status == AttendanceStatus.Excused, "A scan leaves other staff marks alone");

// A lesson linked to a class uses that class; a cancelled one takes nobody.
await using (var db = factory.CreateDbContext())
{
    var lesson = await db.Lessons.SingleAsync(l => l.Id == noVideo);
    var scheduled = new ClassSession
    {
        WorkspaceId = lesson.WorkspaceId, GroupId = groupId, Title = "Monday class",
        StartsAtUtc = now, EndsAtUtc = now.AddHours(1), Status = SessionStatus.Cancelled
    };
    db.ClassSessions.Add(scheduled);
    await db.SaveChangesAsync();
    lesson.SessionId = scheduled.Id;
    await db.SaveChangesAsync();
}
Check(await service.GetSheetAsync(teacher, noVideo, Base) is { CodeSvg: null, Problem: "The class of this lesson was cancelled." },
    "A cancelled class shows no code");
Check(await service.ScanInClassAsync(student, noVideo) is { Marked: false }, "A cancelled class takes no scan");
await using (var db = factory.CreateDbContext())
{
    var lesson = await db.Lessons.SingleAsync(l => l.Id == noVideo);
    var scheduled = await db.ClassSessions.SingleAsync(s => s.Id == lesson.SessionId);
    scheduled.Status = SessionStatus.Scheduled;
    await db.SaveChangesAsync();
}
Check((await service.ScanInClassAsync(student, noVideo)).Marked, "The linked class takes the scan");
await using (var db = factory.CreateDbContext())
{
    var lesson = await db.Lessons.SingleAsync(l => l.Id == noVideo);
    Check(await db.AttendanceRecords.AnyAsync(r => r.SessionId == lesson.SessionId), "The mark is on the linked class");
    lesson.IsArchived = true;
    await db.SaveChangesAsync();
}
Check(await service.ScanInClassAsync(student, noVideo) is { Marked: false, Message: "This lesson is archived." },
    "An archived lesson takes no scan");

// ------------------------------------------------------------ the video code

Check(await service.GetSheetAsync(teacher, video, Base) is { HasVideo: true, CodeSvg: null, VideoLengthUnknown: false },
    "A video lesson has no class code");
Check(await service.GetSheetAsync(teacher, unreadable, Base) is { VideoLengthUnknown: true },
    "The teacher hears about a video without a length");
Check(await service.GetWatchAsync(student, noVideo, Base) is null, "No video, nothing under the lesson");
Check(await service.GetWatchAsync(lapsed, video, Base) is null, "A lapsed student gets no video code");
Check(await service.GetWatchAsync(outsider, video, Base) is null, "An outsider gets no video code");

var watch = await service.GetWatchAsync(student, video, Base);
Check(watch is { RequiredSeconds: 20, WatchedSeconds: 0, IsUnlocked: false, IsMarked: false, CodeSvg: null },
    "Half of the video is needed and the code is locked");
Check(await service.MarkWatchedAsync(student, video, Base) is { IsMarked: false }, "Marking while locked does nothing");
Check((await service.ScanWatchCodeAsync(video, "s1")).Message == "Watch more of the video first.",
    "A video code cannot skip the watching");

// Moves the last report back, as if this much time had passed.
async Task Pass(int seconds)
{
    await using var db = factory.CreateDbContext();
    var row = await db.LessonWatches.SingleAsync();
    row.LastSeenAtUtc = DateTime.UtcNow.AddSeconds(-seconds);
    await db.SaveChangesAsync();
}

await service.ReportWatchingAsync(student, video, false, Base);
await Pass(8);
watch = await service.ReportWatchingAsync(student, video, true, Base);
Check(watch!.WatchedSeconds == 8, "Watched time is counted");
await Pass(600);
watch = await service.ReportWatchingAsync(student, video, false, Base);
Check(watch!.WatchedSeconds == 8, "Time away is not counted");
await Pass(600);
watch = await service.ReportWatchingAsync(student, video, true, Base);
Check(watch is { WatchedSeconds: 20, IsUnlocked: true, IsMarked: false }, "The code unlocks at half");
await using (var db = factory.CreateDbContext())
    Check((await db.LessonWatches.SingleAsync()).WatchedMs is >= 23_000 and < 24_000, "One report never adds more than 15 seconds");
Check(watch.Link!.StartsWith(Base + "attend?w=") && watch.CodeSvg!.Contains("<svg"), "The student gets their own code");

var watchCode = service.ReadWatchCode(CodeOf(watch.Link));
Check(watchCode == (video, "s1"), "The video code names the lesson and the student");
Check(service.ReadClassCode(CodeOf(watch.Link)) is null, "A video code is not a class code");

var pressed = await service.MarkWatchedAsync(student, video, Base);
Check(pressed is { IsMarked: true, Status: AttendanceStatus.Present, CodeSvg: null }, "Pressing the code marks the student");
Check(await service.ScanWatchCodeAsync(video, "s1") is { Marked: true, Message: "Your attendance was already recorded." },
    "Scanning it afterwards changes nothing");
await using (var db = factory.CreateDbContext())
{
    var session = await db.ClassSessions.SingleAsync(s => s.AttendanceForLessonId == video);
    var record = await db.AttendanceRecords.SingleAsync(r => r.SessionId == session.Id);
    Check(record.Method == AttendanceMethod.VideoQr, "It is recorded as coming from the video");
}

Check(await service.GetWatchAsync(student, unreadable, Base) is { IsUnlocked: false, Problem: not null, CodeSvg: null },
    "A video without a length cannot be unlocked");

await using (var db = factory.CreateDbContext())
{
    (await db.Lessons.SingleAsync(l => l.Id == video)).PriceEgp = 50;
    await db.SaveChangesAsync();
}
Check(await service.GetWatchAsync(student, video, Base) is null, "A paid lesson waits for the payment");

// ------------------------------------------------------------ video length

static byte[] Big(uint value)
{
    var bytes = new byte[4];
    BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
    return bytes;
}

static byte[] Big64(ulong value)
{
    var bytes = new byte[8];
    BinaryPrimitives.WriteUInt64BigEndian(bytes, value);
    return bytes;
}

static byte[] Box(string name, params byte[][] content)
{
    var body = content.SelectMany(part => part).ToArray();
    return [.. Big((uint)(8 + body.Length)), .. Encoding.ASCII.GetBytes(name), .. body];
}

// An EBML element of fewer than 127 bytes.
static byte[] Element(byte[] id, byte[] body) => [.. id, (byte)(0x80 | body.Length), .. body];

static int Seconds(byte[] file) => VideoLength.ReadSeconds(new MemoryStream(file));

var start = Box("ftyp", Encoding.ASCII.GetBytes("isom"));
var pictures = Box("mdat", new byte[3_000_000]);
var version0 = Box("mvhd", new byte[4], Big(0), Big(0), Big(1000), Big(90_500));
var version1 = Box("mvhd", [1, 0, 0, 0], Big64(0), Big64(0), Big(600), Big64(600 * 125));
var pieces = Box("mvhd", new byte[4], Big(0), Big(0), Big(1000), Big(0));
var total = Box("mvex", Box("mehd", new byte[4], Big(33_000)));

Check(Seconds([.. start, .. pictures, .. Box("moov", version0)]) == 91, "MP4 with the description at the end");
Check(Seconds([.. start, .. Box("moov", version1), .. pictures]) == 125, "MP4 with long numbers");
Check(Seconds([.. start, .. Box("moov", pieces, total)]) == 33, "MP4 written in pieces");
Check(Seconds([.. start, .. pictures]) == 0, "MP4 without a description");

var duration = new byte[8];
BinaryPrimitives.WriteDoubleBigEndian(duration, 42_500);
var info = Element([0x15, 0x49, 0xA9, 0x66],
    [.. Element([0x2A, 0xD7, 0xB1], [0x0F, 0x42, 0x40]), .. Element([0x44, 0x89], duration)]);
byte[] head = Element([0x1A, 0x45, 0xDF, 0xA3], [0x42, 0x82, 0x84, .. "webm"u8]);
byte[] unbounded = [0x18, 0x53, 0x80, 0x67, 0x01, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF];

Check(Seconds([.. head, .. unbounded, .. info]) == 43, "WebM length");
Check(Seconds([.. head, .. unbounded]) == 0, "WebM without a length");
Check(Seconds(Encoding.ASCII.GetBytes("this is not a video at all")) == 0, "Something else has no length");
Check(Seconds([1, 2]) == 0, "A tiny file has no length");

Console.WriteLine($"\n{passed} checks passed.");
