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
    private readonly string _storageRoot;

    public MaterialService(
        IDbContextFactory<ApplicationDbContext> contextFactory,
        IWebHostEnvironment environment)
    {
        _contextFactory = contextFactory;

        // Outside wwwroot: files are only reachable through the API,
        // which checks the user and the workspace first.
        _storageRoot = Path.Combine(
            environment.ContentRootPath,
            "App_Data",
            "materials");
    }

    // Returns null when the lesson is not found in the workspace.
    public async Task<List<MaterialListItem>?> GetMaterialsAsync(
        ClaimsPrincipal user,
        int lessonId)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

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
                IsPublished = material.IsPublished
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

        var workspaceId = await GetWorkspaceIdAsync(context, user);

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

        var folder = Path.Combine(
            _storageRoot,
            workspaceId.ToString());

        Directory.CreateDirectory(folder);

        // A random name: the original name is never used on disk.
        var storedFileName = $"{Guid.NewGuid():N}{extension}";
        var fullPath = Path.Combine(folder, storedFileName);

        long size;

        try
        {
            size = await SaveFileAsync(content, fullPath, cancellationToken);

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
                IsPublished = false,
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
            TryDelete(fullPath);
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

        var workspaceId = await GetWorkspaceIdAsync(context, user);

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

        return ToItem(material);
    }

    // Returns false when the material is not found in the workspace.
    public async Task<bool> DeleteMaterialAsync(
        ClaimsPrincipal user,
        int id)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        var material = await context.LessonMaterials
            .FirstOrDefaultAsync(item =>
                item.Id == id &&
                item.WorkspaceId == workspaceId);

        if (material is null)
        {
            return false;
        }

        var fullPath = GetFullPath(workspaceId, material.StoredFileName);

        context.LessonMaterials.Remove(material);
        await context.SaveChangesAsync();

        // The row is gone; a leftover file is harmless, so ignore errors.
        TryDelete(fullPath);

        return true;
    }

    // Returns null when the material or its file is missing.
    public async Task<MaterialDownload?> OpenMaterialAsync(
        ClaimsPrincipal user,
        int id)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        var material = await context.LessonMaterials
            .AsNoTracking()
            .Where(item =>
                item.Id == id &&
                item.WorkspaceId == workspaceId)
            .Select(item => new
            {
                item.StoredFileName,
                item.FileName,
                item.ContentType
            })
            .FirstOrDefaultAsync();

        if (material is null)
        {
            return null;
        }

        var fullPath = GetFullPath(workspaceId, material.StoredFileName);

        if (!File.Exists(fullPath))
        {
            return null;
        }

        var stream = new FileStream(
            fullPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 81920,
            useAsync: true);

        return new MaterialDownload(
            stream,
            material.FileName,
            material.ContentType);
    }

    // A student opens a published material of a lesson in a group they
    // are paid up in. Null when anything does not match.
    public async Task<MaterialDownload?> OpenForStudentAsync(
        ClaimsPrincipal user,
        int id)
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
                item.Lesson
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

        var fullPath = GetFullPath(
            material.WorkspaceId,
            material.StoredFileName);

        if (!File.Exists(fullPath))
        {
            return null;
        }

        var stream = new FileStream(
            fullPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 81920,
            useAsync: true);

        return new MaterialDownload(
            stream,
            material.FileName,
            material.ContentType);
    }

    // Copies the upload to disk. There is no size limit (lesson videos can
    // be several GB); a cancelled upload throws and the caller removes the
    // partial file.
    private static async Task<long> SaveFileAsync(
        Stream content,
        string fullPath,
        CancellationToken cancellationToken)
    {
        long total = 0;
        var buffer = new byte[1024 * 1024];

        await using var output = new FileStream(
            fullPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 1024 * 1024,
            useAsync: true);

        int read;

        while ((read = await content.ReadAsync(
                   buffer, cancellationToken)) > 0)
        {
            total += read;

            await output.WriteAsync(
                buffer.AsMemory(0, read),
                cancellationToken);
        }

        if (total == 0)
        {
            throw new ValidationException("The file is empty.");
        }

        return total;
    }

    // StoredFileName is generated by us, but never trust a path blindly.
    private string GetFullPath(int workspaceId, string storedFileName)
    {
        return Path.Combine(
            _storageRoot,
            workspaceId.ToString(),
            Path.GetFileName(storedFileName));
    }

    private static void TryDelete(string path)
    {
        try
        {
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

    // Same rule as the other services: only the teacher who owns the
    // workspace. Replace with a shared helper once Sherif defines
    // memberships for assistants.
    private static async Task<int> GetWorkspaceIdAsync(
        ApplicationDbContext context,
        ClaimsPrincipal user)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);

        if (user.Identity?.IsAuthenticated != true ||
            string.IsNullOrWhiteSpace(userId) ||
            !user.IsInRole(AppRoles.Teacher))
        {
            throw new UnauthorizedAccessException();
        }

        var workspaceId = await context.Workspaces
            .Where(workspace =>
                workspace.IsActive &&
                workspace.OwnerUserId == userId &&
                workspace.Members.Any(member =>
                    member.UserId == userId &&
                    member.IsActive))
            .OrderBy(workspace => workspace.Id)
            .Select(workspace => (int?)workspace.Id)
            .FirstOrDefaultAsync();

        return workspaceId
            ?? throw new UnauthorizedAccessException(
                "No accessible workspace was found.");
    }
}