using Microsoft.Data.SqlClient;

namespace ClassBridge.Services;

// Files uploaded before storage moved into the database are still on disk
// under App_Data. On start-up this copies any of them that are not in the
// StoredFiles table yet, using the same keys the services look up, so old
// materials, homework files and profile pictures keep working.
//
// The files on disk are left where they are. Once the app has run and the
// log shows the import finished, the App_Data/materials, App_Data/homework
// and App_Data/profile-pictures folders can be deleted to free the space.
//
// It also clears rows left by uploads that were cut off by a crash.
public sealed class StoredFileImporter(
    DbFileStore files,
    IWebHostEnvironment environment,
    ILogger<StoredFileImporter> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            var removed = await files.RemoveUnfinishedAsync(TimeSpan.FromDays(1), stoppingToken);

            if (removed > 0)
            {
                logger.LogInformation("Removed {Count} unfinished upload(s) from StoredFiles.", removed);
            }

            var root = Path.Combine(environment.ContentRootPath, "App_Data");

            var imported =
                await ImportWorkspaceFolderAsync(Path.Combine(root, "materials"), DbFileStore.MaterialsArea, stoppingToken) +
                await ImportWorkspaceFolderAsync(Path.Combine(root, "homework"), DbFileStore.HomeworkArea, stoppingToken) +
                await ImportFlatFolderAsync(ProfilePictureStorage.LegacyFolder(environment), DbFileStore.ProfilePicturesArea, stoppingToken);

            if (imported > 0)
            {
                logger.LogInformation(
                    "Copied {Count} file(s) from App_Data into the database. " +
                    "The originals are still on disk and can be deleted once you have checked them.",
                    imported);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (SqlException exception)
        {
            // Most likely the StoredFiles migration has not been applied yet.
            logger.LogError(exception,
                "Could not import files into the database. Run \"dotnet ef database update\" and restart.");
        }
    }

    // materials/{workspaceId}/{storedName} and homework/{workspaceId}/{storedName}
    private async Task<int> ImportWorkspaceFolderAsync(string folder, string area, CancellationToken token)
    {
        if (!Directory.Exists(folder))
        {
            return 0;
        }

        var count = 0;

        foreach (var workspaceFolder in Directory.EnumerateDirectories(folder))
        {
            if (!int.TryParse(Path.GetFileName(workspaceFolder), out var workspaceId))
            {
                continue;
            }

            foreach (var path in Directory.EnumerateFiles(workspaceFolder))
            {
                if (await ImportAsync(path, DbFileStore.Key(area, workspaceId, Path.GetFileName(path)), token))
                {
                    count++;
                }
            }
        }

        return count;
    }

    // profile-pictures/{fileName}
    private async Task<int> ImportFlatFolderAsync(string folder, string area, CancellationToken token)
    {
        if (!Directory.Exists(folder))
        {
            return 0;
        }

        var count = 0;

        foreach (var path in Directory.EnumerateFiles(folder))
        {
            if (await ImportAsync(path, DbFileStore.Key(area, null, Path.GetFileName(path)), token))
            {
                count++;
            }
        }

        return count;
    }

    private async Task<bool> ImportAsync(string path, string key, CancellationToken token)
    {
        try
        {
            if (files.Exists(key))
            {
                return false;
            }

            await using var input = new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024, useAsync: true);

            var length = await files.SaveAsync(
                key, input, DbFileStore.MaxFileBytes, "The file is larger than 2 GB.", token);

            if (length != input.Length)
            {
                files.TryDelete(key);
                logger.LogWarning("Skipped {Path}: copied size did not match the file on disk.", path);
                return false;
            }

            return true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                              or System.ComponentModel.DataAnnotations.ValidationException
                                              or SqlException)
        {
            logger.LogWarning(exception, "Could not copy {Path} into the database; it stays on disk.", path);
            return false;
        }
    }
}
