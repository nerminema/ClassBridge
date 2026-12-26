using System.Diagnostics;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// Makes lower-resolution encodes of published lesson videos in the
// background, so the player can offer a quality menu like a video site's.
// The original upload is always kept and is the player's "Auto" choice;
// this only ever adds smaller, extra copies alongside it. Needs ffmpeg and
// ffprobe on PATH - if either is missing, quality variants are simply never
// offered (checked once per process lifetime, not retried on every run, so
// a missing tool does not slow anything down).
public sealed class VideoTranscodeService(
    IServiceScopeFactory scopes,
    ILogger<VideoTranscodeService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(2);

    // Only resolutions clearly below the source are made, closest ones
    // first, so a near-source video (e.g. 720p) still gets one smaller
    // option without the list growing unbounded.
    private static readonly int[] Ladder = [1080, 720, 480, 360];

    // Below this the original is already small enough that a "quality
    // menu" would have nothing useful to offer.
    private const int MinSourceHeight = 480;

    private const int MaxVariantsPerVideo = 2;
    private const int BatchSize = 3;

    private bool? _toolsAvailable;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            // Let the app finish starting (and migrating) first.
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);

            using var timer = new PeriodicTimer(Interval);

            do
            {
                try
                {
                    await RunOnceAsync(stoppingToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.LogError(exception, "Video transcoding run failed.");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // Shutting down.
        }
    }

    private async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        if (!await ToolsAvailableAsync(cancellationToken))
        {
            return;
        }

        await using var scope = scopes.CreateAsyncScope();
        var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<ApplicationDbContext>>();
        var files = scope.ServiceProvider.GetRequiredService<DbFileStore>();

        List<(int Id, int WorkspaceId, string FileName, string StoredFileName)> candidates;

        await using (var context = await factory.CreateDbContextAsync(cancellationToken))
        {
            var rows = await context.LessonMaterials
                .Where(material => material.IsPublished && !material.VariantsReady)
                .OrderBy(material => material.UploadedAtUtc)
                .Take(50)
                .Select(material => new
                {
                    material.Id,
                    material.WorkspaceId,
                    material.FileName,
                    material.StoredFileName
                })
                .ToListAsync(cancellationToken);

            candidates = rows
                .Select(row => (row.Id, row.WorkspaceId, row.FileName, row.StoredFileName))
                .ToList();
        }

        var processed = 0;

        foreach (var candidate in candidates)
        {
            if (!MaterialLimits.IsPlayableVideo(candidate.FileName))
            {
                // Not a video: nothing to encode, never revisit it.
                await MarkReadyAsync(factory, candidate.Id, cancellationToken);
                continue;
            }

            if (processed >= BatchSize)
            {
                break;
            }

            cancellationToken.ThrowIfCancellationRequested();
            processed++;

            try
            {
                await TranscodeAsync(
                    factory, files, candidate.Id, candidate.WorkspaceId,
                    candidate.StoredFileName, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning(exception, "Transcoding material {Id} failed.", candidate.Id);
                await MarkReadyAsync(factory, candidate.Id, cancellationToken);
            }
        }
    }

    private async Task TranscodeAsync(
        IDbContextFactory<ApplicationDbContext> factory,
        DbFileStore files,
        int materialId,
        int workspaceId,
        string storedFileName,
        CancellationToken cancellationToken)
    {
        var extension = Path.GetExtension(storedFileName);
        var inputPath = Path.Combine(Path.GetTempPath(), $"cb-transcode-{Guid.NewGuid():N}{extension}");

        // The material may have gone to another teacher since it was listed.
        workspaceId = await WorkspaceOfAsync(factory, materialId, cancellationToken) ?? workspaceId;

        await using (var source = files.Open(
                         DbFileStore.Key(DbFileStore.MaterialsArea, workspaceId, storedFileName)))
        {
            if (source is null)
            {
                await MarkReadyAsync(factory, materialId, cancellationToken);
                return;
            }

            await using var destination = File.Create(inputPath);
            await source.CopyToAsync(destination, cancellationToken);
        }

        try
        {
            var sourceHeight = await ProbeHeightAsync(inputPath, cancellationToken);

            if (sourceHeight is not { } height || height < MinSourceHeight)
            {
                await MarkReadyAsync(factory, materialId, cancellationToken);
                return;
            }

            var targets = Ladder
                .Where(rung => rung < height)
                .Take(MaxVariantsPerVideo)
                .ToList();

            foreach (var target in targets)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await EncodeOneAsync(factory, files, materialId, workspaceId, inputPath, target, cancellationToken);
            }

            await MarkReadyAsync(factory, materialId, cancellationToken);
        }
        finally
        {
            TryDeleteFile(inputPath);
        }
    }

    private async Task EncodeOneAsync(
        IDbContextFactory<ApplicationDbContext> factory,
        DbFileStore files,
        int materialId,
        int workspaceId,
        string inputPath,
        int height,
        CancellationToken cancellationToken)
    {
        var outputPath = Path.Combine(Path.GetTempPath(), $"cb-transcode-{Guid.NewGuid():N}.mp4");

        try
        {
            var psi = new ProcessStartInfo("ffmpeg")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };
            foreach (var arg in new[]
                     {
                         "-y", "-i", inputPath,
                         "-vf", $"scale=-2:{height}",
                         "-c:v", "libx264", "-preset", "veryfast", "-crf", "26",
                         "-c:a", "aac", "-b:a", "128k",
                         "-movflags", "+faststart",
                         outputPath
                     })
            {
                psi.ArgumentList.Add(arg);
            }

            using var process = Process.Start(psi)!;
            var stdErr = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.StandardOutput.ReadToEndAsync(cancellationToken);
            await stdErr;
            await process.WaitForExitAsync(cancellationToken);

            if (process.ExitCode != 0 || !File.Exists(outputPath) || new FileInfo(outputPath).Length == 0)
            {
                logger.LogWarning(
                    "ffmpeg exited with {Code} encoding material {Id} at {Height}p.",
                    process.ExitCode, materialId, height);
                return;
            }

            var storedFileName = $"{Guid.NewGuid():N}.mp4";
            var key = DbFileStore.Key(DbFileStore.MaterialsArea, workspaceId, storedFileName);

            long size;
            await using (var output = File.OpenRead(outputPath))
            {
                size = await files.SaveAsync(
                    key, output, DbFileStore.MaxFileBytes,
                    "The encoded video is too large to store.", cancellationToken);
            }

            await using var context = await factory.CreateDbContextAsync(cancellationToken);
            context.MaterialVariants.Add(new MaterialVariant
            {
                MaterialId = materialId,
                Height = height,
                Label = $"{height}p",
                StoredFileName = storedFileName,
                SizeBytes = size
            });
            await context.SaveChangesAsync(cancellationToken);

            // Given to another teacher while this was encoding: the file
            // belongs in their folder. Read only now, after the row is saved,
            // so a move either sees the row or is seen here.
            var owner = await WorkspaceOfAsync(factory, materialId, cancellationToken);

            if (owner is { } moved && moved != workspaceId)
            {
                var newKey = DbFileStore.Key(DbFileStore.MaterialsArea, moved, storedFileName);
                await context.Database.ExecuteSqlInterpolatedAsync(
                    $"UPDATE StoredFiles SET [Key] = {newKey} WHERE [Key] = {key}", cancellationToken);
            }
        }
        finally
        {
            TryDeleteFile(outputPath);
        }
    }

    private static async Task<int?> WorkspaceOfAsync(
        IDbContextFactory<ApplicationDbContext> factory,
        int materialId,
        CancellationToken cancellationToken)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        return await context.LessonMaterials
            .Where(material => material.Id == materialId)
            .Select(material => (int?)material.WorkspaceId)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private static async Task<int?> ProbeHeightAsync(string path, CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo("ffprobe")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (var arg in new[]
                 {
                     "-v", "error", "-select_streams", "v:0",
                     "-show_entries", "stream=height", "-of", "csv=p=0",
                     path
                 })
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = Process.Start(psi)!;
        var output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
        await process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);

        return int.TryParse(output.Trim(), out var height) ? height : null;
    }

    private static async Task MarkReadyAsync(
        IDbContextFactory<ApplicationDbContext> factory,
        int materialId,
        CancellationToken cancellationToken)
    {
        await using var context = await factory.CreateDbContextAsync(cancellationToken);
        await context.LessonMaterials
            .Where(material => material.Id == materialId)
            .ExecuteUpdateAsync(
                set => set.SetProperty(material => material.VariantsReady, true),
                cancellationToken);
    }

    private async Task<bool> ToolsAvailableAsync(CancellationToken cancellationToken)
    {
        if (_toolsAvailable is { } known)
        {
            return known;
        }

        var available = await CanRunAsync("ffmpeg", cancellationToken) &&
                         await CanRunAsync("ffprobe", cancellationToken);

        _toolsAvailable = available;

        if (!available)
        {
            logger.LogWarning(
                "ffmpeg/ffprobe not found on PATH - lesson videos will not get a quality menu until " +
                "both are installed and the app is restarted.");
        }

        return available;
    }

    private static async Task<bool> CanRunAsync(string fileName, CancellationToken cancellationToken)
    {
        try
        {
            var psi = new ProcessStartInfo(fileName, "-version")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            };

            using var process = Process.Start(psi);

            if (process is null)
            {
                return false;
            }

            await process.StandardOutput.ReadToEndAsync(cancellationToken);
            await process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);

            return process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch
        {
            // Best effort; a leftover temp file is harmless.
        }
    }
}
