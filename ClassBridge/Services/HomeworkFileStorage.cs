using System.ComponentModel.DataAnnotations;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Services;

// Student homework files and the rules for them. The bytes live in the
// database (StoredFiles, see DbFileStore); a file is only reachable through
// the API, which checks the user and the submission first.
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

    private readonly DbFileStore _files;

    public HomeworkFileStorage(DbFileStore files)
    {
        _files = files;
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

    // Copies the upload into the database, stopping as soon as it is too
    // big. Returns the stored name and the size.
    public async Task<(string StoredName, long Size)> SaveAsync(
        int workspaceId,
        string extension,
        Stream content,
        CancellationToken cancellationToken)
    {
        var storedName = $"{Guid.NewGuid():N}{extension}";

        var total = await _files.SaveAsync(
            KeyOf(workspaceId, storedName),
            content,
            HomeworkFileLimits.MaxFileBytes,
            "Each file must be 10 MB or smaller.",
            cancellationToken);

        if (total == 0)
        {
            TryDelete(workspaceId, storedName);
            throw new ValidationException("A file is empty.");
        }

        return (storedName, total);
    }

    public Stream? Open(int workspaceId, string storedName) =>
        _files.Open(KeyOf(workspaceId, storedName));

    public void TryDelete(int workspaceId, string storedName) =>
        _files.TryDelete(KeyOf(workspaceId, storedName));

    private static string KeyOf(int workspaceId, string storedName) =>
        DbFileStore.Key(DbFileStore.HomeworkArea, workspaceId, storedName);
}
