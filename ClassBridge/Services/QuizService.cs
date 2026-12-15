using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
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
        int page = 1,
        int? groupId = null)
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

        if (groupId is > 0)
        {
            var id = groupId.Value;
            query = query.Where(quiz => quiz.GroupId == id);
        }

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
                GroupId = quiz.GroupId,
                GroupName = quiz.Group != null ? quiz.Group.Name : null,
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

    public async Task<QuizDetails?> GetQuizAsync(
        ClaimsPrincipal user,
        int id)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        var quiz = await context.Quizzes
            .AsNoTracking()
            .Include(item => item.Group)
            .FirstOrDefaultAsync(item =>
                item.Id == id &&
                item.WorkspaceId == workspaceId &&
                !item.IsArchived);

        return quiz is null ? null : ToDetails(quiz);
    }

    public async Task<QuizDetails> CreateQuizAsync(
        ClaimsPrincipal user,
        SaveQuizRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        Validate(request);

        await GroupAccess.EnsureGroupAsync(
            context,
            workspaceId,
            NormalizeGroupId(request.GroupId));

        var quiz = new Quiz
        {
            WorkspaceId = workspaceId,
            CreatedAtUtc = DateTime.UtcNow
        };

        Apply(quiz, request);

        context.Quizzes.Add(quiz);
        await context.SaveChangesAsync();

        return ToDetails(quiz);
    }

    public async Task<QuizDetails?> UpdateQuizAsync(
        ClaimsPrincipal user,
        int id,
        SaveQuizRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        Validate(request);

        var quiz = await context.Quizzes
            .FirstOrDefaultAsync(item =>
                item.Id == id &&
                item.WorkspaceId == workspaceId &&
                !item.IsArchived);

        if (quiz is null)
        {
            return null;
        }

        // An unchanged group may stay even if it was archived since.
        if (quiz.GroupId != NormalizeGroupId(request.GroupId))
        {
            await GroupAccess.EnsureGroupAsync(
                context,
                workspaceId,
                NormalizeGroupId(request.GroupId));
        }

        // Marks already given must follow the rule they were given under.
        if (quiz.Marking != request.Marking &&
            await context.QuizAttempts.AnyAsync(attempt => attempt.QuizId == quiz.Id))
        {
            throw new ValidationException(
                "Students have already taken this quiz, so its marking can no longer be changed.");
        }

        Apply(quiz, request);
        quiz.UpdatedAtUtc = DateTime.UtcNow;

        await context.SaveChangesAsync();

        return ToDetails(quiz);
    }

    private static void Validate(SaveQuizRequest request)
    {
        Validator.ValidateObject(
            request,
            new ValidationContext(request),
            validateAllProperties: true);
    }

    private static void Apply(Quiz quiz, SaveQuizRequest request)
    {
        quiz.GroupId = NormalizeGroupId(request.GroupId);
        quiz.Title = request.Title.Trim();
        quiz.Description = (request.Description ?? string.Empty).Trim();

        // Dates are always stored as UTC.
        quiz.AvailableFromUtc =
            DateTime.SpecifyKind(request.AvailableFromUtc, DateTimeKind.Utc);
        quiz.AvailableUntilUtc =
            DateTime.SpecifyKind(request.AvailableUntilUtc, DateTimeKind.Utc);

        quiz.DurationMinutes = request.DurationMinutes;
        quiz.MaxAttempts = request.MaxAttempts;
        quiz.PassingPercent = request.PassingPercent;
        quiz.IsPublished = request.IsPublished;
        quiz.Marking = request.Marking;
    }

    // Zero or less means "all students in the workspace".
    private static int? NormalizeGroupId(int? groupId) =>
        groupId is > 0 ? groupId : null;

    private static QuizDetails ToDetails(Quiz quiz)
    {
        return new QuizDetails
        {
            Id = quiz.Id,
            GroupId = quiz.GroupId,
            GroupName = quiz.Group?.Name,
            Title = quiz.Title,
            Description = quiz.Description,
            AvailableFromUtc = quiz.AvailableFromUtc,
            AvailableUntilUtc = quiz.AvailableUntilUtc,
            DurationMinutes = quiz.DurationMinutes,
            MaxAttempts = quiz.MaxAttempts,
            PassingPercent = quiz.PassingPercent,
            IsPublished = quiz.IsPublished,
            Marking = quiz.Marking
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