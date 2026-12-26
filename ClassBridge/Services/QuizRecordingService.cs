using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

public enum RecordingResult
{
    Saved,
    // Not this student's attempt.
    NotFound,
    // The attempt takes no recording (any more), or this is not video.
    Refused,
    // Earlier pieces are missing: the recorder has to start again.
    Gap,
    // Try the same piece again shortly.
    Busy
}

// The camera recordings of open camera quizzes: the student's browser sends
// them piece by piece while the quiz runs, and the teacher (or an assistant
// of the quiz's group) watches them.
public sealed class QuizRecordingService
{
    public const int MaxPieceBytes = 5 * 1024 * 1024;

    // Limits for one attempt, far above what a quiz records.
    private const long MaxAttemptBytes = 1024L * 1024 * 1024;
    private const int MaxParts = 100;

    // Pieces still on their way when the attempt ends are taken this long.
    private static readonly TimeSpan Late = TimeSpan.FromMinutes(10);

    private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;
    private readonly QuizRecordingFiles _files;
    private readonly ILogger<QuizRecordingService> _logger;

    public QuizRecordingService(
        IDbContextFactory<ApplicationDbContext> contextFactory,
        QuizRecordingFiles files,
        ILogger<QuizRecordingService> logger)
    {
        _contextFactory = contextFactory;
        _files = files;
        _logger = logger;
    }

    // ---- the student's side ----

    // key names one run of the recorder; offset is where the piece belongs
    // in it, and elapsedMs how long the run had lasted when it was cut.
    public async Task<RecordingResult> AppendAsync(
        ClaimsPrincipal user,
        int attemptId,
        long key,
        long offset,
        int elapsedMs,
        string? type,
        ReadOnlyMemory<byte> piece,
        CancellationToken cancellationToken = default)
    {
        var contentType = type switch
        {
            "webm" => "video/webm",
            "mp4" => "video/mp4",
            _ => null
        };

        if (contentType is null || key <= 0 || offset < 0 ||
            piece.IsEmpty || piece.Length > MaxPieceBytes)
        {
            return RecordingResult.Refused;
        }

        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);

        var attempt = await context.QuizAttempts
            .AsNoTracking()
            .Include(item => item.Quiz)
            .FirstOrDefaultAsync(item => item.Id == attemptId, cancellationToken);

        if (attempt is null)
        {
            return RecordingResult.NotFound;
        }

        var access = await StudentAccess.ResolveAsync(
            context, user, attempt.WorkspaceId, attempt.Quiz.GroupId);

        if (access is null || access.StudentId != attempt.StudentId)
        {
            return RecordingResult.NotFound;
        }

        var now = DateTime.UtcNow;
        var ended = attempt.SubmittedAtUtc ??
                    StudentWorkService.DeadlineOf(attempt.StartedAtUtc, attempt.Quiz) +
                    StudentWorkService.Grace;

        if (!attempt.CameraRequired || now > ended + Late)
        {
            return RecordingResult.Refused;
        }

        // No run can have lasted longer than the attempt itself.
        var longest = (now - attempt.StartedAtUtc).TotalMilliseconds + 60_000;
        var duration = (int)Math.Clamp(elapsedMs, 0, Math.Min(longest, int.MaxValue));

        var part = await context.QuizRecordings.FirstOrDefaultAsync(
            item => item.AttemptId == attemptId && item.Key == key,
            cancellationToken);

        if (part is null)
        {
            if (offset != 0)
            {
                return RecordingResult.Gap;
            }

            if (!LooksLikeVideo(piece.Span, contentType) ||
                await context.QuizRecordings.CountAsync(
                    item => item.AttemptId == attemptId, cancellationToken) >= MaxParts)
            {
                return RecordingResult.Refused;
            }

            part = new QuizRecording
            {
                AttemptId = attemptId,
                Key = key,
                ContentType = contentType,
                StartedAtUtc = now.AddMilliseconds(-duration),
                UpdatedAtUtc = now
            };
            context.QuizRecordings.Add(part);

            try
            {
                await context.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                // The first piece arrived twice at once.
                return RecordingResult.Busy;
            }
        }
        else if (part.ContentType != contentType)
        {
            return RecordingResult.Refused;
        }

        var others = await context.QuizRecordings
            .Where(item => item.AttemptId == attemptId && item.Id != part.Id)
            .SumAsync(item => item.Bytes, cancellationToken);

        if (others + offset + piece.Length > MaxAttemptBytes)
        {
            return RecordingResult.Refused;
        }

        try
        {
            if (!await _files.WriteAsync(
                    attempt.WorkspaceId, attemptId, part.Id, contentType,
                    offset, piece, cancellationToken))
            {
                return RecordingResult.Gap;
            }
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException)
        {
            // The same piece still being written, a full disk or a folder
            // the site may not write to.
            _logger.LogWarning(
                exception, "Could not write the camera recording of attempt {AttemptId}.", attemptId);
            return RecordingResult.Busy;
        }

        part.Bytes = Math.Max(part.Bytes, offset + piece.Length);
        part.DurationMs = Math.Max(part.DurationMs, duration);
        part.UpdatedAtUtc = now;
        await context.SaveChangesAsync(cancellationToken);

        return RecordingResult.Saved;
    }

    // A recording starts with the header of its format, so nothing else can
    // be stored under its name.
    private static bool LooksLikeVideo(ReadOnlySpan<byte> start, string contentType) =>
        contentType == "video/webm"
            ? start.Length >= 4 && start[..4].SequenceEqual(new byte[] { 0x1A, 0x45, 0xDF, 0xA3 })
            : start.Length >= 8 && start.Slice(4, 4).SequenceEqual("ftyp"u8);

    // ---- the teacher's side ----

    // Null when the attempt is not found or was not taken on camera.
    public async Task<QuizRecordingView?> GetAsync(ClaimsPrincipal user, int attemptId)
    {
        await using var context = await _contextFactory.CreateDbContextAsync();

        var attempt = await FindForStaffAsync(context, user, attemptId);

        if (attempt is null)
        {
            return null;
        }

        var parts = await context.QuizRecordings
            .AsNoTracking()
            .Where(item => item.AttemptId == attemptId && item.Bytes > 0)
            .OrderBy(item => item.StartedAtUtc)
            .ThenBy(item => item.Id)
            .ToListAsync();

        var now = DateTime.UtcNow;
        var deadline = StudentWorkService.DeadlineOf(attempt.StartedAtUtc, attempt.Quiz);
        var end = attempt.SubmittedAtUtc ?? (now < deadline ? now : deadline);

        return new QuizRecordingView
        {
            AttemptId = attempt.Id,
            QuizId = attempt.QuizId,
            QuizTitle = attempt.Quiz.Title,
            StudentName = attempt.Student.FullName,
            StudentCode = attempt.Student.StudentCode,
            AttemptNumber = attempt.AttemptNumber,
            StartedAtUtc = attempt.StartedAtUtc,
            SubmittedAtUtc = attempt.SubmittedAtUtc,
            AttemptSeconds = Math.Max(0, (int)(end - attempt.StartedAtUtc).TotalSeconds),
            Parts = parts
                .Select(item => new QuizRecordingPart
                {
                    Id = item.Id,
                    StartedAtUtc = item.StartedAtUtc,
                    Seconds = ToSeconds(item.DurationMs)
                })
                .ToList()
        };
    }

    // One part of the recording, to play. The caller disposes the stream.
    public async Task<(Stream Content, string ContentType)?> OpenAsync(
        ClaimsPrincipal user,
        int attemptId,
        int recordingId)
    {
        await using var context = await _contextFactory.CreateDbContextAsync();

        var attempt = await FindForStaffAsync(context, user, attemptId);

        if (attempt is null)
        {
            return null;
        }

        var part = await context.QuizRecordings
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == recordingId && item.AttemptId == attemptId);

        if (part is null)
        {
            return null;
        }

        var content = _files.OpenRead(
            attempt.WorkspaceId, attemptId, part.Id, part.ContentType);

        return content is null ? null : (content, part.ContentType);
    }

    // The teacher, or an assistant of the quiz's group.
    private static async Task<QuizAttempt?> FindForStaffAsync(
        ApplicationDbContext context,
        ClaimsPrincipal user,
        int attemptId)
    {
        var scope = await StaffAccess.ResolveAsync(context, user);
        var workspaceId = scope.WorkspaceId;
        var all = scope.IsOwner;
        var groups = scope.GroupIds;

        return await context.QuizAttempts
            .AsNoTracking()
            .Include(item => item.Quiz)
            .Include(item => item.Student)
            .FirstOrDefaultAsync(item =>
                item.Id == attemptId &&
                item.WorkspaceId == workspaceId &&
                item.CameraRequired &&
                (all || groups.Contains(item.Quiz.GroupId ?? 0)));
    }

    // ---- shared ----

    internal static async Task<int> RecordedSecondsAsync(
        ApplicationDbContext context,
        int attemptId) =>
        ToSeconds(await context.QuizRecordings
            .Where(item => item.AttemptId == attemptId)
            .SumAsync(item => (long)item.DurationMs));

    // Rounded up, so a recording of under a second still counts as one.
    internal static int ToSeconds(long milliseconds) =>
        (int)((milliseconds + 999) / 1000);
}
