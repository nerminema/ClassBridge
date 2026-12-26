using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// A downloadable file. The caller must dispose the stream.
public sealed record MaterialDownload(
    Stream Content,
    string FileName,
    string ContentType);

public sealed class MaterialService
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
            [".png"] = "image/png",
            [".jpg"] = "image/jpeg",
            [".jpeg"] = "image/jpeg",
            [".mp4"] = "video/mp4",
            [".m4v"] = "video/mp4",
            [".webm"] = "video/webm",
            [".mov"] = "video/quicktime",
            [".mkv"] = "video/x-matroska",
            [".avi"] = "video/x-msvideo"
        };

    private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;
    private readonly DbFileStore _files;

    // The bytes live in the database (StoredFiles); files are only reachable
    // through the API, which checks the user and the workspace first.
    public MaterialService(
        IDbContextFactory<ApplicationDbContext> contextFactory,
        DbFileStore files)
    {
        _contextFactory = contextFactory;
        _files = files;
    }

    // Returns null when the lesson is not found in the workspace.
    public async Task<List<MaterialListItem>?> GetMaterialsAsync(
        ClaimsPrincipal user,
        int lessonId)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user, lessonId);

        var lessonExists = await context.Lessons
            .AnyAsync(lesson =>
                lesson.Id == lessonId &&
                lesson.WorkspaceId == workspaceId &&
                !lesson.IsArchived);

        if (!lessonExists)
        {
            return null;
        }

        return await context.LessonMaterials
            .AsNoTracking()
            .Where(material =>
                material.LessonId == lessonId &&
                material.WorkspaceId == workspaceId)
            .OrderBy(material => material.UploadedAtUtc)
            .ThenBy(material => material.Id)
            .Select(material => new MaterialListItem
            {
                Id = material.Id,
                Title = material.Title,
                FileName = material.FileName,
                SizeBytes = material.SizeBytes,
                IsPublished = material.IsPublished,
                Qualities = material.Variants
                    .OrderByDescending(variant => variant.Height)
                    .Select(variant => variant.Label)
                    .ToList(),
                EbookId = context.Ebooks
                    .Where(ebook => ebook.MaterialId == material.Id)
                    .Select(ebook => (int?)ebook.Id)
                    .FirstOrDefault(),
                EbookStatus = context.Ebooks
                    .Where(ebook => ebook.MaterialId == material.Id)
                    .Select(ebook => ebook.Status.ToString())
                    .FirstOrDefault(),
                EbookPublished = context.Ebooks
                    .Any(ebook => ebook.MaterialId == material.Id && ebook.IsPublished)
            })
            .ToListAsync();
    }

    // Returns null when the lesson is not found in the workspace.
    public async Task<MaterialListItem?> UploadAsync(
        ClaimsPrincipal user,
        int lessonId,
        string? title,
        string fileName,
        Stream content,
        CancellationToken cancellationToken = default)
    {
        var originalName = Path.GetFileName(fileName ?? string.Empty).Trim();
        var extension = Path.GetExtension(originalName).ToLowerInvariant();

        if (string.IsNullOrWhiteSpace(originalName) ||
            !ContentTypes.ContainsKey(extension) ||
            !MaterialLimits.AllowedExtensions.Contains(extension))
        {
            throw new ValidationException(
                "This file type is not allowed.");
        }

        if (originalName.Length > 260)
        {
            throw new ValidationException(
                "The file name is too long.");
        }

        // Check the real content, not just the name: an .exe renamed to
        // .pdf must not be stored and handed to students.
        var header = new byte[512];
        var headerLength = await content.ReadAtLeastAsync(
            header, header.Length, throwOnEndOfStream: false, cancellationToken);

        if (headerLength > 0 &&
            !MaterialSignatures.Matches(extension, header.AsSpan(0, headerLength)))
        {
            throw new ValidationException(
                "The file's content doesn't match its type. Check that it really is a " +
                extension.TrimStart('.').ToUpperInvariant() + " file.");
        }

        // Put the bytes we already read back in front of the rest.
        content = new PrefixedStream(header.AsMemory(0, headerLength), content);

        title = string.IsNullOrWhiteSpace(title)
            ? Path.GetFileNameWithoutExtension(originalName)
            : title.Trim();

        if (title.Length > 200)
        {
            title = title[..200];
        }

        if (title.Length < 2)
        {
            throw new ValidationException(
                "Title must be between 2 and 200 characters.");
        }

        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);

        var workspaceId = await GetWorkspaceIdAsync(context, user, lessonId);

        var lessonExists = await context.Lessons
            .AnyAsync(
                lesson =>
                    lesson.Id == lessonId &&
                    lesson.WorkspaceId == workspaceId &&
                    !lesson.IsArchived,
                cancellationToken);

        if (!lessonExists)
        {
            return null;
        }

        // A random name: the original name is never used as the key.
        var storedFileName = $"{Guid.NewGuid():N}{extension}";
        var key = DbFileStore.Key(DbFileStore.MaterialsArea, workspaceId, storedFileName);

        // Lesson videos can be large; the only cap is the database's own
        // 2 GB per file.
        var size = await _files.SaveAsync(
            key,
            content,
            MaterialLimits.MaxFileBytes,
            "Each file must be 2 GB or smaller. Compress the video or split it into parts.",
            cancellationToken);

        try
        {
            if (size == 0)
            {
                throw new ValidationException("The file is empty.");
            }

            var now = DateTime.UtcNow;

            var material = new LessonMaterial
            {
                WorkspaceId = workspaceId,
                LessonId = lessonId,
                Title = title,
                FileName = originalName,
                ContentType = ContentTypes[extension],
                SizeBytes = size,
                StoredFileName = storedFileName,
                // Students see a new file straight away; the teacher can unpublish it.
                IsPublished = true,
                PublishedAtUtc = now,
                UploadedAtUtc = now,
                UploadedByUserId = user.FindFirstValue(
                    ClaimTypes.NameIdentifier)
            };

            context.LessonMaterials.Add(material);
            await context.SaveChangesAsync(cancellationToken);

            return ToItem(material);
        }
        catch
        {
            // Do not leave an orphan file when something fails.
            _files.TryDelete(key);
            throw;
        }
    }

    // Returns null when the material is not found in the workspace.
    public async Task<MaterialListItem?> UpdateMaterialAsync(
        ClaimsPrincipal user,
        int id,
        UpdateMaterialRequest request)
    {
        var input = new UpdateMaterialRequest
        {
            Title = (request.Title ?? string.Empty).Trim(),
            IsPublished = request.IsPublished
        };

        Validator.ValidateObject(
            input,
            new ValidationContext(input),
            validateAllProperties: true);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdForMaterialAsync(context, user, id);

        var material = await context.LessonMaterials
            .FirstOrDefaultAsync(item =>
                item.Id == id &&
                item.WorkspaceId == workspaceId);

        if (material is null)
        {
            return null;
        }

        material.Title = input.Title;

        if (input.IsPublished && !material.IsPublished)
        {
            material.PublishedAtUtc = DateTime.UtcNow;
        }
        else if (!input.IsPublished)
        {
            material.PublishedAtUtc = null;
        }

        material.IsPublished = input.IsPublished;

        await context.SaveChangesAsync();

        // The answer keeps the interactive version, so a rename or publish
        // does not make the page forget it.
        var ebook = await context.Ebooks
            .Where(entry => entry.MaterialId == material.Id)
            .Select(entry => new { entry.Id, Status = entry.Status.ToString(), entry.IsPublished })
            .FirstOrDefaultAsync();

        var item = ToItem(material);
        item.EbookId = ebook?.Id;
        item.EbookStatus = ebook?.Status;
        item.EbookPublished = ebook?.IsPublished ?? false;

        return item;
    }

    // Returns false when the material is not found in the workspace.
    public async Task<bool> DeleteMaterialAsync(
        ClaimsPrincipal user,
        int id)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdForMaterialAsync(context, user, id);

        var material = await context.LessonMaterials
            .FirstOrDefaultAsync(item =>
                item.Id == id &&
                item.WorkspaceId == workspaceId);

        if (material is null)
        {
            return false;
        }

        var key = DbFileStore.Key(
            DbFileStore.MaterialsArea, workspaceId, material.StoredFileName);

        // The interactive ebook of a PDF goes with it.
        await Ebooks.EbookService.DeleteForMaterialAsync(
            context, _files, workspaceId, id);

        context.LessonMaterials.Remove(material);
        await context.SaveChangesAsync();

        // A group copied from another one shares its files; keep the file
        // while any other material still points at it.
        var shared = await context.LessonMaterials.AnyAsync(item =>
            item.WorkspaceId == workspaceId &&
            item.StoredFileName == material.StoredFileName);

        // The row is gone; a leftover file is harmless, so ignore errors.
        if (!shared) _files.TryDelete(key);

        return true;
    }

    // Returns null when the material or its file is missing. quality picks
    // a lower-resolution encode (e.g. "480p") made by VideoTranscodeService;
    // null, unknown, or not-yet-ready falls back to the original upload.
    public async Task<MaterialDownload?> OpenMaterialAsync(
        ClaimsPrincipal user,
        int id,
        string? quality = null)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdForMaterialAsync(context, user, id);

        var material = await context.LessonMaterials
            .AsNoTracking()
            .Where(item =>
                item.Id == id &&
                item.WorkspaceId == workspaceId)
            .Select(item => new
            {
                item.StoredFileName,
                item.FileName,
                item.ContentType,
                Variant = item.Variants
                    .Where(variant => variant.Label == quality)
                    .Select(variant => (string?)variant.StoredFileName)
                    .FirstOrDefault()
            })
            .FirstOrDefaultAsync();

        if (material is null)
        {
            return null;
        }

        var storedFileName = material.Variant ?? material.StoredFileName;
        var contentType = material.Variant is null ? material.ContentType : "video/mp4";

        var stream = _files.Open(DbFileStore.Key(
            DbFileStore.MaterialsArea, workspaceId, storedFileName));

        if (stream is null)
        {
            return null;
        }

        return new MaterialDownload(
            stream,
            material.FileName,
            contentType);
    }

    // A student opens a published material of a lesson in a group they
    // are paid up in. Null when anything does not match. quality picks a
    // lower-resolution encode (e.g. "480p"); null, unknown, or
    // not-yet-ready falls back to the original upload.
    public async Task<MaterialDownload?> OpenForStudentAsync(
        ClaimsPrincipal user,
        int id,
        string? quality = null)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var material = await context.LessonMaterials
            .AsNoTracking()
            .Where(item =>
                item.Id == id &&
                item.IsPublished &&
                !item.Lesson.IsArchived)
            .Select(item => new
            {
                item.WorkspaceId,
                item.StoredFileName,
                item.FileName,
                item.ContentType,
                GroupId = item.Lesson.GroupId,
                item.Lesson,
                Variant = item.Variants
                    .Where(variant => variant.Label == quality)
                    .Select(variant => (string?)variant.StoredFileName)
                    .FirstOrDefault()
            })
            .FirstOrDefaultAsync();

        if (material is null)
        {
            return null;
        }

        if (await StudentAccess.ResolveAsync(
                context,
                user,
                material.WorkspaceId,
                material.GroupId) is null)
        {
            return null;
        }

        // A paid lesson's files open only after the student bought it.
        if (!await GroupBilling.CanOpenLessonAsync(
                context,
                material.Lesson,
                GroupRole.Student,
                user.FindFirstValue(ClaimTypes.NameIdentifier)!))
        {
            return null;
        }

        var storedFileName = material.Variant ?? material.StoredFileName;
        var contentType = material.Variant is null ? material.ContentType : "video/mp4";

        var stream = _files.Open(DbFileStore.Key(
            DbFileStore.MaterialsArea, material.WorkspaceId, storedFileName));

        if (stream is null)
        {
            return null;
        }

        return new MaterialDownload(
            stream,
            material.FileName,
            contentType);
    }

    private static MaterialListItem ToItem(LessonMaterial material)
    {
        return new MaterialListItem
        {
            Id = material.Id,
            Title = material.Title,
            FileName = material.FileName,
            SizeBytes = material.SizeBytes,
            IsPublished = material.IsPublished
        };
    }

    // The teacher, or an assistant of the lesson's group.
    private static async Task<int> GetWorkspaceIdAsync(
        ApplicationDbContext context,
        ClaimsPrincipal user,
        int lessonId) =>
        (await StaffAccess.ForLessonAsync(context, user, lessonId)).WorkspaceId;

    // The same check, starting from a material.
    private static async Task<int> GetWorkspaceIdForMaterialAsync(
        ApplicationDbContext context,
        ClaimsPrincipal user,
        int materialId)
    {
        var scope = await StaffAccess.ResolveAsync(context, user);

        if (!scope.IsOwner)
        {
            var material = await context.LessonMaterials
                .Where(item => item.Id == materialId && item.WorkspaceId == scope.WorkspaceId)
                .Select(item => new { item.Lesson.GroupId })
                .FirstOrDefaultAsync();

            if (material is not null && !scope.Covers(material.GroupId))
            {
                throw new UnauthorizedAccessException();
            }
        }

        return scope.WorkspaceId;
    }
}