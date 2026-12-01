using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

public sealed class QuizService
{
    private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;

    public QuizService(
        IDbContextFactory<ApplicationDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    public async Task<QuizListResponse> GetQuizzesAsync(
        ClaimsPrincipal user,
        string? search,
        QuizStatus? status,
        int page = 1)
    {
        const int pageSize = 20;

        if (page < 1 || page > int.MaxValue / pageSize)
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

        var now = DateTime.UtcNow;

        var query = context.Quizzes
            .AsNoTracking()
            .Where(quiz =>
                quiz.WorkspaceId == workspaceId &&
                !quiz.IsArchived);

        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(quiz => quiz.Title.Contains(search));
        }

        // The status is not stored: it is calculated from the dates.
        query = status switch
        {
            QuizStatus.Draft => query.Where(quiz => !quiz.IsPublished),
            QuizStatus.Upcoming => query.Where(quiz =>
                quiz.IsPublished && now < quiz.AvailableFromUtc),
            QuizStatus.Available => query.Where(quiz =>
                quiz.IsPublished &&
                now >= quiz.AvailableFromUtc &&
                now <= quiz.AvailableUntilUtc),
            QuizStatus.Closed => query.Where(quiz =>
                quiz.IsPublished && now > quiz.AvailableUntilUtc),
            _ => query
        };

        var totalCount = await query.CountAsync();

        var items = await query
            .OrderByDescending(quiz => quiz.AvailableFromUtc)
            .ThenBy(quiz => quiz.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(quiz => new QuizListItem
            {
                Id = quiz.Id,
                Title = quiz.Title,
                AvailableFromUtc = quiz.AvailableFromUtc,
                AvailableUntilUtc = quiz.AvailableUntilUtc,
                DurationMinutes = quiz.DurationMinutes,
                MaxAttempts = quiz.MaxAttempts,
                PassingPercent = quiz.PassingPercent,
                IsPublished = quiz.IsPublished
            })
            .ToListAsync();

        foreach (var item in items)
        {
            item.Status = GetStatus(
                item.IsPublished,
                item.AvailableFromUtc,
                item.AvailableUntilUtc,
                now);
        }

        return new QuizListResponse
        {
            Items = items,
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize
        };
    }

    private static QuizStatus GetStatus(
        bool isPublished,
        DateTime availableFromUtc,
        DateTime availableUntilUtc,
        DateTime now)
    {
        if (!isPublished)
        {
            return QuizStatus.Draft;
        }

        if (now < availableFromUtc)
        {
            return QuizStatus.Upcoming;
        }

        if (now > availableUntilUtc)
        {
            return QuizStatus.Closed;
        }

        return QuizStatus.Available;
    }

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

        // Same rule as StudentService: the teacher's first active
        // owned workspace.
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