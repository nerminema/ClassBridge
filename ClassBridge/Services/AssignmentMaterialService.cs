using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// Reference files a teacher attaches to an assignment (a worksheet, a
// reading) - separate from a student's own homework submission files. The
// bytes live in the database (StoredFiles, see DbFileStore).
public sealed class AssignmentMaterialService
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
            [".jpeg"] = "image/jpeg"
        };

    private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;
    private readonly DbFileStore _files;

    public AssignmentMaterialService(
        IDbContextFactory<ApplicationDbContext> contextFactory,
        DbFileStore files)
    {
        _contextFactory = contextFactory;
        _files = files;
    }

    // Returns null when the assignment is not found (or not in this user's scope).
    public async Task<List<AssignmentMaterialItem>?> GetMaterialsAsync(
        ClaimsPrincipal user,
        int assignmentId)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var scope = await StaffAccess.ForAssignmentAsync(context, user, assignmentId);

        var exists = await context.Assignments.AnyAsync(assignment =>
            assignment.Id == assignmentId &&
            assignment.WorkspaceId == scope.WorkspaceId &&
            !assignment.IsArchived);

        if (!exists)
        {
            return null;
        }

        return await context.AssignmentMaterials
            .AsNoTracking()
            .Where(material => material.AssignmentId == assignmentId)
            .OrderBy(material => material.UploadedAtUtc)
            .ThenBy(material => material.Id)
            .Select(material => new AssignmentMaterialItem
            {
                Id = material.Id,
                Title = material.Title,
                FileName = material.FileName,
                SizeBytes = material.SizeBytes
            })
            .ToListAsync();
    }

    // Returns null when the assignment is not found (or not in this user's scope).
    public async Task<AssignmentMaterialItem?> UploadAsync(
        ClaimsPrincipal user,
        int assignmentId,
        string? title,
        string fileName,
        Stream content,
        CancellationToken cancellationToken = default)
    {
        var originalName = Path.GetFileName(fileName ?? string.Empty).Trim();
        var extension = Path.GetExtension(originalName).ToLowerInvariant();

        if (string.IsNullOrWhiteSpace(originalName) ||
            !ContentTypes.ContainsKey(extension) ||
            !AssignmentMaterialLimits.AllowedExtensions.Contains(extension))
        {
            throw new ValidationException("This file type is not allowed.");
        }

        if (originalName.Length > 260)
        {
            throw new ValidationException("The file name is too long.");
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
            throw new ValidationException("Title must be between 2 and 200 characters.");
        }

        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);

        var scope = await StaffAccess.ForAssignmentAsync(context, user, assignmentId);

        var assignment = await context.Assignments
            .FirstOrDefaultAsync(item =>
                item.Id == assignmentId &&
                item.WorkspaceId == scope.WorkspaceId &&
                !item.IsArchived,
                cancellationToken);

        if (assignment is null)
        {
            return null;
        }

        var count = await context.AssignmentMaterials
            .CountAsync(material => material.AssignmentId == assignmentId, cancellationToken);

        if (count >= AssignmentMaterialLimits.MaxFiles)
        {
            throw new ValidationException(
                $"An assignment can have at most {AssignmentMaterialLimits.MaxFiles} files.");
        }

        var storedFileName = $"{Guid.NewGuid():N}{extension}";
        var key = DbFileStore.Key(DbFileStore.AssignmentsArea, scope.WorkspaceId, storedFileName);

        var size = await _files.SaveAsync(
            key,
            content,
            AssignmentMaterialLimits.MaxFileBytes,
            "Each file must be 25 MB or smaller.",
            cancellationToken);

        try
        {
            if (size == 0)
            {
                throw new ValidationException("The file is empty.");
            }

            var material = new AssignmentMaterial
            {
                WorkspaceId = scope.WorkspaceId,
                AssignmentId = assignmentId,
                Title = title,
                FileName = originalName,
                ContentType = ContentTypes[extension],
                SizeBytes = size,
                StoredFileName = storedFileName,
                UploadedAtUtc = DateTime.UtcNow,
                UploadedByUserId = user.FindFirstValue(ClaimTypes.NameIdentifier)
            };

            context.AssignmentMaterials.Add(material);
            await context.SaveChangesAsync(cancellationToken);

            return ToItem(material);
        }
        catch
        {
            _files.TryDelete(key);
            throw;
        }
    }

    // Returns false when the material is not found (or not in this user's scope).
    public async Task<bool> DeleteMaterialAsync(
        ClaimsPrincipal user,
        int id)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var scope = await StaffAccess.ResolveAsync(context, user);

        var material = await context.AssignmentMaterials
            .FirstOrDefaultAsync(item =>
                item.Id == id &&
                item.WorkspaceId == scope.WorkspaceId);

        if (material is null)
        {
            return false;
        }

        if (!scope.IsOwner)
        {
            var assignment = await context.Assignments
                .Where(item => item.Id == material.AssignmentId)
                .Select(item => new { item.GroupId })
                .FirstOrDefaultAsync();

            if (assignment is not null && !scope.Covers(assignment.GroupId))
            {
                throw new UnauthorizedAccessException();
            }
        }

        var key = DbFileStore.Key(
            DbFileStore.AssignmentsArea, scope.WorkspaceId, material.StoredFileName);

        context.AssignmentMaterials.Remove(material);
        await context.SaveChangesAsync();

        _files.TryDelete(key);

        return true;
    }

    // The teacher or an assistant of the assignment's group. Null when the
    // material or its file is missing.
    public async Task<MaterialDownload?> OpenMaterialAsync(
        ClaimsPrincipal user,
        int id)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var scope = await StaffAccess.ResolveAsync(context, user);

        var material = await context.AssignmentMaterials
            .AsNoTracking()
            .Where(item =>
                item.Id == id &&
                item.WorkspaceId == scope.WorkspaceId)
            .Select(item => new
            {
                item.StoredFileName,
                item.FileName,
                item.ContentType,
                item.AssignmentId
            })
            .FirstOrDefaultAsync();

        if (material is null)
        {
            return null;
        }

        if (!scope.IsOwner)
        {
            var assignment = await context.Assignments
                .Where(item => item.Id == material.AssignmentId)
                .Select(item => new { item.GroupId })
                .FirstOrDefaultAsync();

            if (assignment is not null && !scope.Covers(assignment.GroupId))
            {
                throw new UnauthorizedAccessException();
            }
        }

        var stream = _files.Open(DbFileStore.Key(
            DbFileStore.AssignmentsArea, scope.WorkspaceId, material.StoredFileName));

        return stream is null
            ? null
            : new MaterialDownload(stream, material.FileName, material.ContentType);
    }

    // A student of a published, non-archived assignment's group. Null when
    // anything does not match.
    public async Task<MaterialDownload?> OpenForStudentAsync(
        ClaimsPrincipal user,
        int id)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var material = await context.AssignmentMaterials
            .AsNoTracking()
            .Where(item =>
                item.Id == id &&
                item.Assignment.IsPublished &&
                !item.Assignment.IsArchived)
            .Select(item => new
            {
                item.WorkspaceId,
                item.StoredFileName,
                item.FileName,
                item.ContentType,
                GroupId = item.Assignment.GroupId
            })
            .FirstOrDefaultAsync();

        if (material is null)
        {
            return null;
        }

        if (await StudentAccess.ResolveAsync(
                context, user, material.WorkspaceId, material.GroupId) is null)
        {
            return null;
        }

        var stream = _files.Open(DbFileStore.Key(
            DbFileStore.AssignmentsArea, material.WorkspaceId, material.StoredFileName));

        return stream is null
            ? null
            : new MaterialDownload(stream, material.FileName, material.ContentType);
    }

    private static AssignmentMaterialItem ToItem(AssignmentMaterial material)
    {
        return new AssignmentMaterialItem
        {
            Id = material.Id,
            Title = material.Title,
            FileName = material.FileName,
            SizeBytes = material.SizeBytes
        };
    }
}
