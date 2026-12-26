using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using QRCoder;

namespace ClassBridge.Services;

// What a scanned code did.
public sealed record LessonScan(
    bool Marked,
    string Message,
    string? LessonTitle = null,
    string? StudentName = null);

// QR attendance on a lesson. A scan writes an ordinary attendance mark.
// A lesson without video: the teacher or an assistant shows a code in
// class, renewed all the time, and each student scans it.
// A lesson with video: under the video each student gets a code of their
// own, once half of the video's length has been counted here.
public sealed class LessonAttendanceService
{
    // The screen shows a new class code every 30 seconds; an older one
    // still works for a little, for a phone that was slow.
    private static readonly TimeSpan ClassCodeLife = TimeSpan.FromSeconds(90);

    // For a student who has to sign in after scanning.
    private static readonly TimeSpan SignInLife = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan WatchCodeLife = TimeSpan.FromMinutes(10);

    // The most one report of watching can add.
    private const int MaxReportMs = 15_000;

    private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;
    private readonly AttendanceService _attendance;
    private readonly DbFileStore _files;
    private readonly ITimeLimitedDataProtector _protector;

    public LessonAttendanceService(
        IDbContextFactory<ApplicationDbContext> contextFactory,
        AttendanceService attendance,
        DbFileStore files,
        IDataProtectionProvider protection)
    {
        _contextFactory = contextFactory;
        _attendance = attendance;
        _files = files;
        _protector = protection
            .CreateProtector("ClassBridge.LessonAttendance")
            .ToTimeLimitedDataProtector();
    }

    // ---------------------------------------------------------------
    // Teachers and assistants
    // ---------------------------------------------------------------

    // Null when this person takes no attendance for the lesson.
    public async Task<LessonAttendanceSheet?> GetSheetAsync(
        ClaimsPrincipal user,
        int lessonId,
        string baseUri,
        CancellationToken cancellationToken = default)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);
        var scope = await StaffAccess.ResolveAsync(context, user);

        var lesson = await context.Lessons.AsNoTracking().FirstOrDefaultAsync(
            item => item.Id == lessonId && item.WorkspaceId == scope.WorkspaceId,
            cancellationToken);

        if (lesson is null || !scope.Covers(lesson.GroupId))
        {
            return null;
        }

        if (lesson.GroupId is not { } groupId)
        {
            return new LessonAttendanceSheet { HasGroup = false };
        }

        var level = scope.IsOwner
            ? AttendanceAccess.Correct
            : await context.GroupMembers
                .Where(member =>
                    member.GroupId == groupId &&
                    member.UserId == scope.UserId &&
                    member.Role == GroupRole.Assistant &&
                    member.Status == GroupMemberStatus.Active)
                .Select(member => member.AttendanceLevel)
                .FirstOrDefaultAsync(cancellationToken);

        if (level < AttendanceAccess.View)
        {
            return null;
        }

        var videos = await VideosAsync(context, lesson.Id, cancellationToken);

        var sheet = new LessonAttendanceSheet
        {
            HasVideo = videos.Count > 0,
            Problem = await BlockedAsync(context, lesson, cancellationToken),
            ZoneId = await context.Workspaces
                .Where(workspace => workspace.Id == lesson.WorkspaceId)
                .Select(workspace => workspace.TimeZoneId)
                .SingleAsync(cancellationToken),
            StudentCount = await GroupAccess
                .StudentsInGroup(context, lesson.WorkspaceId, groupId)
                .CountAsync(cancellationToken)
        };

        if (sheet.HasVideo)
        {
            sheet.VideoLengthUnknown =
                await VideoSecondsAsync(context, videos, cancellationToken) is null;
        }
        else if (sheet.Problem is null && level >= AttendanceAccess.Mark)
        {
            sheet.Link = $"{baseUri}attend?c={_protector.Protect($"c:{lesson.Id}", ClassCodeLife)}";
            sheet.CodeSvg = Svg(sheet.Link);
        }

        if (await FindSessionAsync(context, lesson, cancellationToken) is { } session)
        {
            sheet.Marks = await (
                from record in context.AttendanceRecords.AsNoTracking()
                join student in context.Students.AsNoTracking()
                    on record.StudentId equals student.Id
                where record.SessionId == session.Id
                orderby record.MarkedAtUtc descending
                select new LessonAttendanceMark
                {
                    StudentId = student.Id,
                    StudentName = student.FullName,
                    StudentCode = student.StudentCode,
                    Status = record.Status,
                    Method = record.Method,
                    MarkedAtUtc = record.MarkedAtUtc
                })
                .ToListAsync(cancellationToken);
        }

        return sheet;
    }

    // ---------------------------------------------------------------
    // Codes
    // ---------------------------------------------------------------

    // The lesson of a code shown in class. Null when the code is old,
    // changed or not ours - the same for every code below.
    public int? ReadClassCode(string code) =>
        Read(code, "c", 1) is [var lesson] && int.TryParse(lesson, out var id) ? id : null;

    // A student who scans while signed out signs in first. Their pass works
    // only in the browser holding the key, so the address cannot be sent on.
    public string CreateSignInPass(int lessonId, string browserKey) =>
        _protector.Protect($"p:{lessonId}:{Hash(browserKey)}", SignInLife);

    public int? ReadSignInPass(string pass, string? browserKey) =>
        browserKey is not null &&
        Read(pass, "p", 2) is [var lesson, var hash] &&
        hash == Hash(browserKey) &&
        int.TryParse(lesson, out var id)
            ? id
            : null;

    // The code under a video names the student who watched it.
    public (int LessonId, string UserId)? ReadWatchCode(string code) =>
        Read(code, "w", 2) is [var lesson, var userId] && int.TryParse(lesson, out var id)
            ? (id, userId)
            : null;

    private string[]? Read(string code, string kind, int parts)
    {
        try
        {
            var split = _protector.Unprotect(code, out _).Split(':');
            return split.Length == parts + 1 && split[0] == kind ? split[1..] : null;
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException)
        {
            return null;
        }
    }

    private static string Hash(string value) =>
        Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private static string Svg(string text)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);

        return new SvgQRCode(data).GetGraphic(
            4, "#000000", "#ffffff", drawQuietZones: true, SvgQRCode.SizingMode.ViewBoxAttribute);
    }

    // ---------------------------------------------------------------
    // Scans
    // ---------------------------------------------------------------

    // A signed-in student scanned the code shown in class.
    public async Task<LessonScan> ScanInClassAsync(
        ClaimsPrincipal user,
        int lessonId,
        CancellationToken cancellationToken = default)
    {
        var userId = StudentAccess.GetUserId(user);

        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);

        var lesson = await context.Lessons.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == lessonId, cancellationToken);

        return lesson is null
            ? new LessonScan(false, "This lesson was not found.")
            : await MarkAsync(context, lesson, userId, AttendanceMethod.ClassroomQr, cancellationToken);
    }

    // The code under a video, scanned with a phone that need not be signed
    // in: the code itself says whose it is.
    public async Task<LessonScan> ScanWatchCodeAsync(
        int lessonId,
        string studentUserId,
        CancellationToken cancellationToken = default)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);

        var watching = await context.Users.AnyAsync(
            item => item.Id == studentUserId && !item.IsDisabled, cancellationToken)
            ? await WatchingAsync(context, AsStudent(studentUserId), lessonId, cancellationToken)
            : null;

        if (watching is null)
        {
            return new LessonScan(false, "This lesson is not open to you any more.");
        }

        var state = await StateAsync(context, watching, null, cancellationToken);

        if (state.Problem is { } problem)
        {
            return new LessonScan(false, problem, watching.Lesson.Title);
        }

        return state.IsUnlocked
            ? await MarkAsync(context, watching.Lesson, studentUserId, AttendanceMethod.VideoQr, cancellationToken)
            : new LessonScan(false, "Watch more of the video first.", watching.Lesson.Title);
    }

    private async Task<LessonScan> MarkAsync(
        ApplicationDbContext context,
        Lesson lesson,
        string studentUserId,
        AttendanceMethod method,
        CancellationToken cancellationToken)
    {
        if (await BlockedAsync(context, lesson, cancellationToken) is { } reason)
        {
            return new LessonScan(false, reason, lesson.Title);
        }

        var student = lesson.GroupId is not { } groupId
            ? null
            : await GroupAccess
                .StudentsInGroup(context, lesson.WorkspaceId, groupId)
                .Where(item => item.UserId == studentUserId)
                .Select(item => new { item.Id, item.FullName })
                .FirstOrDefaultAsync(cancellationToken);

        if (student is null)
        {
            return new LessonScan(false, "You are not a student of this lesson's group.", lesson.Title);
        }

        var session = await SessionToMarkAsync(context, lesson, cancellationToken);
        var (added, _) = await _attendance.RecordScanAsync(
            context, session, student.Id, studentUserId, method, cancellationToken);

        return new LessonScan(
            true,
            added ? "You are marked present." : "Your attendance was already recorded.",
            lesson.Title,
            student.FullName);
    }

    // Why nobody can be marked for this lesson, or null.
    private static async Task<string?> BlockedAsync(
        ApplicationDbContext context,
        Lesson lesson,
        CancellationToken cancellationToken)
    {
        if (lesson.IsArchived)
        {
            return "This lesson is archived.";
        }

        var open = await context.Groups.AnyAsync(
            group => group.Id == lesson.GroupId &&
                     group.WorkspaceId == lesson.WorkspaceId &&
                     !group.IsArchived &&
                     group.SuspendedAtUtc == null &&
                     group.Workspace.IsActive,
            cancellationToken);

        if (!open)
        {
            return "Attendance is closed for this group.";
        }

        var cancelled = lesson.SessionId is { } linked && await context.ClassSessions.AnyAsync(
            session => session.Id == linked && session.Status == SessionStatus.Cancelled,
            cancellationToken);

        return cancelled ? "The class of this lesson was cancelled." : null;
    }

    // The class that holds the lesson's attendance: the one the lesson is
    // linked to, or else the one made for it.
    private static async Task<ClassSession?> FindSessionAsync(
        ApplicationDbContext context,
        Lesson lesson,
        CancellationToken cancellationToken) =>
        await context.ClassSessions.FirstOrDefaultAsync(
            session => session.Id == lesson.SessionId &&
                       session.WorkspaceId == lesson.WorkspaceId &&
                       (session.GroupId == null || session.GroupId == lesson.GroupId),
            cancellationToken)
        ?? await context.ClassSessions.FirstOrDefaultAsync(
            session => session.AttendanceForLessonId == lesson.Id &&
                       session.GroupId == lesson.GroupId &&
                       session.WorkspaceId == lesson.WorkspaceId,
            cancellationToken);

    private static async Task<ClassSession> SessionToMarkAsync(
        ApplicationDbContext context,
        Lesson lesson,
        CancellationToken cancellationToken)
    {
        if (await FindSessionAsync(context, lesson, cancellationToken) is { } existing)
        {
            return existing;
        }

        var now = DateTime.UtcNow;
        var session = new ClassSession
        {
            WorkspaceId = lesson.WorkspaceId,
            GroupId = lesson.GroupId,
            Title = lesson.Title.Length > 150 ? lesson.Title[..150] : lesson.Title,
            StartsAtUtc = now,
            EndsAtUtc = now.AddHours(1),
            AttendanceForLessonId = lesson.Id
        };
        context.ClassSessions.Add(session);

        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return session;
        }
        catch (DbUpdateException)
        {
            // Another student's scan made it a moment ago.
            context.ChangeTracker.Clear();
            var made = await FindSessionAsync(context, lesson, cancellationToken);
            if (made is null) throw;
            return made;
        }
    }

    // ---------------------------------------------------------------
    // Watching a lesson's video
    // ---------------------------------------------------------------

    private sealed record Watching(
        Lesson Lesson,
        string UserId,
        int StudentId,
        List<LessonMaterial> Videos);

    // Null when there is nothing to show under the lesson: no video, or a
    // lesson this student cannot open.
    public async Task<LessonWatchState?> GetWatchAsync(
        ClaimsPrincipal user,
        int lessonId,
        string baseUri,
        CancellationToken cancellationToken = default)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);
        var watching = await WatchingAsync(context, user, lessonId, cancellationToken);

        return watching is null
            ? null
            : await StateAsync(context, watching, baseUri, cancellationToken);
    }

    // The page reports while the lesson video plays in front of the student.
    // watched: the video played since the last report, so that time counts.
    public async Task<LessonWatchState?> ReportWatchingAsync(
        ClaimsPrincipal user,
        int lessonId,
        bool watched,
        string baseUri,
        CancellationToken cancellationToken = default)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);
        var watching = await WatchingAsync(context, user, lessonId, cancellationToken);

        if (watching is null)
        {
            return null;
        }

        await CountAsync(context, watching, watched, cancellationToken);
        return await StateAsync(context, watching, baseUri, cancellationToken);
    }

    // The student pressed their code on the lesson page.
    public async Task<LessonWatchState?> MarkWatchedAsync(
        ClaimsPrincipal user,
        int lessonId,
        string baseUri,
        CancellationToken cancellationToken = default)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);
        var watching = await WatchingAsync(context, user, lessonId, cancellationToken);

        if (watching is null)
        {
            return null;
        }

        var state = await StateAsync(context, watching, baseUri, cancellationToken);

        if (!state.IsUnlocked || state.IsMarked || state.Problem is not null)
        {
            return state;
        }

        await MarkAsync(context, watching.Lesson, watching.UserId, AttendanceMethod.VideoQr, cancellationToken);
        return await StateAsync(context, watching, baseUri, cancellationToken);
    }

    private async Task<Watching?> WatchingAsync(
        ApplicationDbContext context,
        ClaimsPrincipal user,
        int lessonId,
        CancellationToken cancellationToken)
    {
        var lesson = await context.Lessons.AsNoTracking().FirstOrDefaultAsync(
            item => item.Id == lessonId && !item.IsArchived, cancellationToken);

        if (lesson?.GroupId is null ||
            await StudentAccess.ResolveAsync(context, user, lesson.WorkspaceId, lesson.GroupId)
                is not { } access ||
            !(await StudentWorkService.PriceAsync(context, lesson, access.UserId)).Unlocked)
        {
            return null;
        }

        var videos = await VideosAsync(context, lesson.Id, cancellationToken);

        return videos.Count == 0
            ? null
            : new Watching(lesson, access.UserId, access.StudentId, videos);
    }

    private static async Task CountAsync(
        ApplicationDbContext context,
        Watching watching,
        bool watched,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var row = await context.LessonWatches.FirstOrDefaultAsync(
            item => item.LessonId == watching.Lesson.Id && item.StudentId == watching.StudentId,
            cancellationToken);

        if (row is null)
        {
            context.LessonWatches.Add(new LessonWatch
            {
                WorkspaceId = watching.Lesson.WorkspaceId,
                LessonId = watching.Lesson.Id,
                StudentId = watching.StudentId,
                LastSeenAtUtc = now
            });
        }
        else
        {
            // Never more than the time that really passed, so reporting
            // more often gains nothing.
            if (watched)
            {
                var passed = (long)(now - row.LastSeenAtUtc).TotalMilliseconds;
                row.WatchedMs = (int)Math.Min(
                    int.MaxValue, row.WatchedMs + Math.Clamp(passed, 0, MaxReportMs));
            }

            row.LastSeenAtUtc = now;
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException) when (row is null)
        {
            // Another tab started the count a moment ago.
            context.ChangeTracker.Clear();
        }
    }

    // baseUri null: the numbers only, without a code.
    private async Task<LessonWatchState> StateAsync(
        ApplicationDbContext context,
        Watching watching,
        string? baseUri,
        CancellationToken cancellationToken)
    {
        var state = new LessonWatchState
        {
            Problem = await BlockedAsync(context, watching.Lesson, cancellationToken)
        };

        if (await FindSessionAsync(context, watching.Lesson, cancellationToken) is { } session)
        {
            state.Status = await context.AttendanceRecords
                .Where(record => record.SessionId == session.Id &&
                                 record.StudentId == watching.StudentId)
                .Select(record => (AttendanceStatus?)record.Status)
                .FirstOrDefaultAsync(cancellationToken);
            state.IsMarked = state.Status is not (null or AttendanceStatus.Absent);
        }

        var seconds = await VideoSecondsAsync(context, watching.Videos, cancellationToken);

        if (seconds is null)
        {
            state.Problem ??= "The length of this video could not be read. Ask your teacher to mark your attendance.";
            return state;
        }

        var watchedMs = await context.LessonWatches
            .Where(item => item.LessonId == watching.Lesson.Id && item.StudentId == watching.StudentId)
            .Select(item => (int?)item.WatchedMs)
            .FirstOrDefaultAsync(cancellationToken) ?? 0;

        state.RequiredSeconds = (seconds.Value + 1) / 2;
        state.WatchedSeconds = Math.Min(watchedMs / 1000, state.RequiredSeconds);
        state.IsUnlocked = watchedMs >= state.RequiredSeconds * 1000L;

        if (baseUri is not null && state.IsUnlocked && !state.IsMarked && state.Problem is null)
        {
            var code = _protector.Protect($"w:{watching.Lesson.Id}:{watching.UserId}", WatchCodeLife);
            state.Link = $"{baseUri}attend?w={code}";
            state.CodeSvg = Svg(state.Link);
        }

        return state;
    }

    // The student a watch code names, checked like a signed-in one.
    private static ClaimsPrincipal AsStudent(string userId) => new(new ClaimsIdentity(
        [new Claim(ClaimTypes.NameIdentifier, userId), new Claim(ClaimTypes.Role, AppRoles.Student)],
        "LessonCode"));

    // ---------------------------------------------------------------
    // Videos
    // ---------------------------------------------------------------

    private static Task<List<LessonMaterial>> VideosAsync(
        ApplicationDbContext context,
        int lessonId,
        CancellationToken cancellationToken) =>
        context.LessonMaterials
            .Where(item => item.LessonId == lessonId && item.IsPublished &&
                           (item.ContentType == "video/mp4" ||
                            item.ContentType == "video/webm" ||
                            item.ContentType == "video/quicktime"))
            .ToListAsync(cancellationToken);

    // The videos' length together, read from each file once. Null when one
    // of them does not say.
    private async Task<int?> VideoSecondsAsync(
        ApplicationDbContext context,
        List<LessonMaterial> videos,
        CancellationToken cancellationToken)
    {
        foreach (var video in videos.Where(video => video.DurationSeconds is null))
        {
            video.DurationSeconds = ReadSeconds(video.WorkspaceId, video.StoredFileName);
        }

        // Some recorders leave the length out. The smaller copies made in
        // the background (VideoTranscodeService) always carry it.
        foreach (var video in videos.Where(video => video.DurationSeconds == 0))
        {
            var copy = await context.MaterialVariants
                .Where(variant => variant.MaterialId == video.Id)
                .Select(variant => variant.StoredFileName)
                .FirstOrDefaultAsync(cancellationToken);

            if (copy is not null)
            {
                video.DurationSeconds = ReadSeconds(video.WorkspaceId, copy);
            }
        }

        await context.SaveChangesAsync(cancellationToken);

        return videos.Any(video => video.DurationSeconds is not > 0)
            ? null
            : videos.Sum(video => video.DurationSeconds!.Value);
    }

    private int ReadSeconds(int workspaceId, string storedFileName)
    {
        using var file = _files.Open(DbFileStore.Key(
            DbFileStore.MaterialsArea, workspaceId, storedFileName));
        return file is null ? 0 : VideoLength.ReadSeconds(file);
    }
}
