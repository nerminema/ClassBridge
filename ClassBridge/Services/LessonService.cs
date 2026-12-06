using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

public sealed class LessonService
{
    private const int PageSize = 20;

    private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;

    public LessonService(
        IDbContextFactory<ApplicationDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    public async Task<LessonListResponse> GetLessonsAsync(
        ClaimsPrincipal user,
        string? search,
        int? groupId,
        int page = 1)
    {
        if (page < 1 || page > int.MaxValue / PageSize)
        {
            throw new ValidationException("Invalid page number.");
        }

        search = search?.Trim();

        if (search?.Length > 100)
        {
            throw new ValidationException(
                "Search text cannot exceed 100 characters.");
        }

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        var query = context.Lessons
            .AsNoTracking()
            .Where(lesson =>
                lesson.WorkspaceId == workspaceId &&
                !lesson.IsArchived);

        if (groupId is > 0)
        {
            var id = groupId.Value;
            query = query.Where(lesson => lesson.GroupId == id);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(lesson => lesson.Title.Contains(search));
        }

        var totalCount = await query.CountAsync();

        var items = await Project(
                query
                    .OrderByDescending(lesson => lesson.CreatedAtUtc)
                    .ThenByDescending(lesson => lesson.Id)
                    .Skip((page - 1) * PageSize)
                    .Take(PageSize))
            .ToListAsync();

        return new LessonListResponse
        {
            Items = items,
            TotalCount = totalCount,
            Page = page,
            PageSize = PageSize
        };
    }

    public async Task<LessonListItem?> GetLessonAsync(
        ClaimsPrincipal user,
        int id)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        return await FindItemAsync(context, workspaceId, id);
    }

    public async Task<LessonListItem> CreateLessonAsync(
        ClaimsPrincipal user,
        SaveLessonRequest request)
    {
        var input = Normalize(request);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        await GroupAccess.EnsureGroupAsync(context, workspaceId, input.GroupId);
        await ValidateSessionAsync(context, workspaceId, input);

        var lesson = new Lesson
        {
            WorkspaceId = workspaceId,
            GroupId = input.GroupId,
            SessionId = input.SessionId,
            Title = input.Title,
            Summary = input.Summary
        };

        context.Lessons.Add(lesson);
        await context.SaveChangesAsync();

        return await FindItemAsync(context, workspaceId, lesson.Id)
            ?? throw new InvalidOperationException(
                "The lesson could not be loaded after saving.");
    }

    // Returns null when the lesson is not found in the workspace.
    public async Task<LessonListItem?> UpdateLessonAsync(
        ClaimsPrincipal user,
        int id,
        SaveLessonRequest request)
    {
        var input = Normalize(request);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        var lesson = await context.Lessons
            .FirstOrDefaultAsync(item =>
                item.Id == id &&
                item.WorkspaceId == workspaceId &&
                !item.IsArchived);

        if (lesson is null)
        {
            return null;
        }

        // An unchanged group may stay even if it was archived since.
        if (lesson.GroupId != input.GroupId)
        {
            await GroupAccess.EnsureGroupAsync(
                context,
                workspaceId,
                input.GroupId);
        }

        await ValidateSessionAsync(context, workspaceId, input);

        lesson.GroupId = input.GroupId;
        lesson.SessionId = input.SessionId;
        lesson.Title = input.Title;
        lesson.Summary = input.Summary;
        lesson.UpdatedAtUtc = DateTime.UtcNow;

        await context.SaveChangesAsync();

        return await FindItemAsync(context, workspaceId, lesson.Id);
    }

    private static Task<LessonListItem?> FindItemAsync(
        ApplicationDbContext context,
        int workspaceId,
        int id)
    {
        return Project(
                context.Lessons
                    .AsNoTracking()
                    .Where(lesson =>
                        lesson.Id == id &&
                        lesson.WorkspaceId == workspaceId &&
                        !lesson.IsArchived))
            .FirstOrDefaultAsync();
    }

    private static IQueryable<LessonListItem> Project(
        IQueryable<Lesson> query)
    {
        return query.Select(lesson => new LessonListItem
        {
            Id = lesson.Id,
            GroupId = lesson.GroupId,
            GroupName = lesson.Group != null ? lesson.Group.Name : null,
            SessionId = lesson.SessionId,
            SessionTitle = lesson.Session != null
                ? lesson.Session.Title
                : null,
            SessionStartsAtUtc = lesson.Session != null
                ? lesson.Session.StartsAtUtc
                : (DateTime?)null,
            Title = lesson.Title,
            Summary = lesson.Summary,
            CreatedAtUtc = lesson.CreatedAtUtc,
            Materials = lesson.Materials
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
                .ToList()
        });
    }

    private static SaveLessonRequest Normalize(SaveLessonRequest request)
    {
        var input = new SaveLessonRequest
        {
            GroupId = request.GroupId,
            SessionId = request.SessionId is > 0
                ? request.SessionId
                : null,
            Title = (request.Title ?? string.Empty).Trim(),
            Summary = NormalizeOptional(request.Summary)
        };

        Validator.ValidateObject(
            input,
            new ValidationContext(input),
            validateAllProperties: true);

        return input;
    }

    // A linked session must belong to the same workspace and group.
    private static async Task ValidateSessionAsync(
        ApplicationDbContext context,
        int workspaceId,
        SaveLessonRequest input)
    {
        if (input.SessionId is not { } sessionId)
        {
            return;
        }

        var session = await context.ClassSessions
            .AsNoTracking()
            .Where(item =>
                item.Id == sessionId &&
                item.WorkspaceId == workspaceId)
            .Select(item => new { item.GroupId })
            .FirstOrDefaultAsync();

        if (session is null)
        {
            throw new ValidationException(
                "The selected session was not found.");
        }

        if (session.GroupId != input.GroupId)
        {
            throw new ValidationException(
                "The selected session belongs to a different group.");
        }
    }

    private static string? NormalizeOptional(string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? null
            : value.Trim();
    }

    // Same rule as StudentService: only the teacher who owns the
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