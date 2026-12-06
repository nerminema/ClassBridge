using System.ComponentModel.DataAnnotations;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Services;

// Where student homework files live on disk, and the rules for them.
// Outside wwwroot: a file is only reachable through the API, which checks
// the user and the submission first.
public sealed class HomeworkFileStorage
{
    private static readonly Dictionary<string, string> ContentTypes =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [".pdf"] = "application/pdf",
            [".doc"] = "application/msword",
            [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            [".ppt"] = "application/vnd.ms-powerpoint",
            [".pptx"] = "application/vnd.openxmlformats-officedocument.presentationml.presentation",
            [".xls"] = "application/vnd.ms-excel",
            [".xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            [".txt"] = "text/plain",
            [".csv"] = "text/csv",
            [".png"] = "image/png",
            [".jpg"] = "image/jpeg",
            [".jpeg"] = "image/jpeg",
            [".gif"] = "image/gif",
            [".webp"] = "image/webp",
            [".zip"] = "application/zip"
        };

    private readonly string _root;

    public HomeworkFileStorage(IWebHostEnvironment environment)
        : this(Path.Combine(
            environment.ContentRootPath,
            "App_Data",
            "homework"))
    {
    }

    public HomeworkFileStorage(string root)
    {
        _root = root;
    }

    // The clean name and the content type for an allowed upload; throws a
    // ValidationException for anything else. The type comes from our own
    // table, never from the browser.
    public static (string Name, string Extension, string ContentType)
        Check(string? fileName)
    {
        var name = Path.GetFileName(fileName ?? string.Empty).Trim();
        var extension = Path.GetExtension(name).ToLowerInvariant();

        if (name.Length == 0 ||
            !ContentTypes.TryGetValue(extension, out var contentType) ||
            !HomeworkFileLimits.AllowedExtensions.Contains(extension))
        {
            throw new ValidationException(
                "This file type is not allowed. Allowed types: " +
                string.Join(", ", HomeworkFileLimits.AllowedExtensions) + ".");
        }

        if (name.Length > 260)
        {
            throw new ValidationException("The file name is too long.");
        }

        return (name, extension, contentType);
    }

    // Copies the upload to disk, stopping as soon as it is too big.
    // Returns the stored name and the size.
    public async Task<(string StoredName, long Size)> SaveAsync(
        int workspaceId,
        string extension,
        Stream content,
        CancellationToken cancellationToken)
    {
        var folder = Path.Combine(_root, workspaceId.ToString());
        Directory.CreateDirectory(folder);

        var storedName = $"{Guid.NewGuid():N}{extension}";
        var fullPath = Path.Combine(folder, storedName);

        long total = 0;
        var buffer = new byte[81920];

        try
        {
            await using (var output = new FileStream(
                             fullPath,
                             FileMode.CreateNew,
                             FileAccess.Write,
                             FileShare.None,
                             bufferSize: 81920,
                             useAsync: true))
            {
                int read;

                while ((read = await content.ReadAsync(
                           buffer,
                           cancellationToken)) > 0)
                {
                    total += read;

                    if (total > HomeworkFileLimits.MaxFileBytes)
                    {
                        throw new ValidationException(
                            "Each file must be 10 MB or smaller.");
                    }

                    await output.WriteAsync(
                        buffer.AsMemory(0, read),
                        cancellationToken);
                }
            }

            if (total == 0)
            {
                throw new ValidationException("A file is empty.");
            }
        }
        catch
        {
            TryDelete(workspaceId, storedName);
            throw;
        }

        return (storedName, total);
    }

    public Stream? Open(int workspaceId, string storedName)
    {
        var path = GetPath(workspaceId, storedName);

        return File.Exists(path)
            ? new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 81920,
                useAsync: true)
            : null;
    }

    public void TryDelete(int workspaceId, string storedName)
    {
        try
        {
            var path = GetPath(workspaceId, storedName);

            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    // The stored name is ours, but never trust a path blindly.
    private string GetPath(int workspaceId, string storedName) =>
        Path.Combine(
            _root,
            workspaceId.ToString(),
            Path.GetFileName(storedName));
}
