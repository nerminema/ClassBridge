using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

public sealed class QuestionBankService
{
    private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;

    public QuestionBankService(
        IDbContextFactory<ApplicationDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    public async Task<QuestionBankResponse?> GetBankAsync(
        ClaimsPrincipal user,
        int lessonId,
        QuestionType? type)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        var lesson = await context.Lessons
            .AsNoTracking()
            .FirstOrDefaultAsync(item =>
                item.Id == lessonId &&
                item.WorkspaceId == workspaceId &&
                !item.IsArchived);

        if (lesson is null)
        {
            return null;
        }

        var query = context.QuestionBankItems
            .AsNoTracking()
            .Where(item =>
                item.WorkspaceId == workspaceId &&
                item.LessonId == lessonId &&
                !item.IsArchived);

        var counts = await query
            .GroupBy(item => item.Type)
            .Select(group => new BankTypeCount
            {
                Type = group.Key,
                Count = group.Count()
            })
            .ToListAsync();

        if (type is { } selected)
        {
            query = query.Where(item => item.Type == selected);
        }

        var items = await query
            .Include(item => item.Options)
            .OrderBy(item => item.Number)
            .ToListAsync();

        return new QuestionBankResponse
        {
            LessonId = lesson.Id,
            LessonTitle = lesson.Title,
            TotalCount = counts.Sum(entry => entry.Count),
            Counts = counts.OrderBy(entry => entry.Type).ToList(),
            Items = items.Select(ToDetails).ToList()
        };
    }

    public async Task<BankItemDetails?> GetItemAsync(
        ClaimsPrincipal user,
        int lessonId,
        int itemId)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        return await FindDetailsAsync(
            context,
            workspaceId,
            lessonId,
            itemId);
    }

    public async Task<BankItemDetails?> CreateItemAsync(
        ClaimsPrincipal user,
        int lessonId,
        SaveQuestionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        Validate(request);

        var lessonExists = await context.Lessons.AnyAsync(lesson =>
            lesson.Id == lessonId &&
            lesson.WorkspaceId == workspaceId &&
            !lesson.IsArchived);

        if (!lessonExists)
        {
            return null;
        }

        var item = new QuestionBankItem
        {
            WorkspaceId = workspaceId,
            LessonId = lessonId,
            CreatedAtUtc = DateTime.UtcNow
        };

        Apply(item, request);

        foreach (var option in BuildOptions(request))
        {
            item.Options.Add(option);
        }

        context.QuestionBankItems.Add(item);

        // Two questions saved at the same moment can pick the same number.
        // The database refuses the second one, which then takes the next.
        for (var attempt = 1; ; attempt++)
        {
            item.Number = await NextNumberAsync(context, lessonId);

            try
            {
                await context.SaveChangesAsync();
                break;
            }
            catch (DbUpdateException) when (attempt < 5)
            {
            }
        }

        return await FindDetailsAsync(
            context,
            workspaceId,
            lessonId,
            item.Id);
    }

    // Removed questions are counted too, so a number is never used twice.
    private static async Task<int> NextNumberAsync(
        ApplicationDbContext context,
        int lessonId)
    {
        return (await context.QuestionBankItems
            .Where(item => item.LessonId == lessonId)
            .MaxAsync(item => (int?)item.Number) ?? 0) + 1;
    }

    public async Task<BankItemDetails?> UpdateItemAsync(
        ClaimsPrincipal user,
        int lessonId,
        int itemId,
        SaveQuestionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        Validate(request);

        var existing = await context.QuestionBankItems
            .Include(item => item.Options)
            .FirstOrDefaultAsync(item =>
                item.Id == itemId &&
                item.LessonId == lessonId &&
                item.WorkspaceId == workspaceId &&
                !item.IsArchived);

        if (existing is null)
        {
            return null;
        }

        Apply(existing, request);
        existing.UpdatedAtUtc = DateTime.UtcNow;

        // The options are replaced as a whole.
        context.QuestionBankOptions.RemoveRange(existing.Options.ToList());

        foreach (var option in BuildOptions(request))
        {
            option.ItemId = existing.Id;
            context.QuestionBankOptions.Add(option);
        }

        await context.SaveChangesAsync();

        return await FindDetailsAsync(
            context,
            workspaceId,
            lessonId,
            itemId);
    }

    // The question is archived, not deleted. Quizzes that were built
    // from it keep their own copy.
    public async Task<bool> DeleteItemAsync(
        ClaimsPrincipal user,
        int lessonId,
        int itemId)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        var existing = await context.QuestionBankItems
            .FirstOrDefaultAsync(item =>
                item.Id == itemId &&
                item.LessonId == lessonId &&
                item.WorkspaceId == workspaceId &&
                !item.IsArchived);

        if (existing is null)
        {
            return false;
        }

        existing.IsArchived = true;
        existing.UpdatedAtUtc = DateTime.UtcNow;

        await context.SaveChangesAsync();

        return true;
    }

    private static async Task<BankItemDetails?> FindDetailsAsync(
        ApplicationDbContext context,
        int workspaceId,
        int lessonId,
        int itemId)
    {
        var item = await context.QuestionBankItems
            .AsNoTracking()
            .Include(entry => entry.Options)
            .FirstOrDefaultAsync(entry =>
                entry.Id == itemId &&
                entry.LessonId == lessonId &&
                entry.WorkspaceId == workspaceId &&
                !entry.IsArchived);

        return item is null ? null : ToDetails(item);
    }

    private static void Validate(SaveQuestionRequest request)
    {
        Validator.ValidateObject(
            request,
            new ValidationContext(request),
            validateAllProperties: true);
    }

    private static void Apply(
        QuestionBankItem item,
        SaveQuestionRequest request)
    {
        item.Type = request.Type;
        item.Text = request.Text.Trim();
        item.DefaultPoints = request.Points;

        // The model answer is for written questions only.
        item.ModelAnswer =
            request.Type == QuestionType.Written &&
            !string.IsNullOrWhiteSpace(request.ModelAnswer)
                ? request.ModelAnswer.Trim()
                : null;
    }

    private static List<QuestionBankOption> BuildOptions(
        SaveQuestionRequest request)
    {
        var source = request.Options ?? new List<QuestionOptionDto>();

        if (request.Type == QuestionType.TrueFalse)
        {
            var trueIsCorrect = source[0].IsCorrect;

            return new List<QuestionBankOption>
            {
                new QuestionBankOption
                {
                    Text = "True",
                    IsCorrect = trueIsCorrect,
                    SortOrder = 1
                },
                new QuestionBankOption
                {
                    Text = "False",
                    IsCorrect = !trueIsCorrect,
                    SortOrder = 2
                }
            };
        }

        // In these types every entry is a correct answer by itself.
        var allCorrect =
            request.Type == QuestionType.FillBlank ||
            request.Type == QuestionType.Matching ||
            request.Type == QuestionType.Ordering;

        return source
            .Select((option, index) => new QuestionBankOption
            {
                Text = option.Text.Trim(),
                MatchText = request.Type == QuestionType.Matching
                    ? option.MatchText!.Trim()
                    : null,
                IsCorrect = allCorrect || option.IsCorrect,
                SortOrder = index + 1
            })
            .ToList();
    }

    private static BankItemDetails ToDetails(QuestionBankItem item)
    {
        return new BankItemDetails
        {
            Id = item.Id,
            LessonId = item.LessonId,
            Number = item.Number,
            Type = item.Type,
            Text = item.Text,
            Points = item.DefaultPoints,
            ModelAnswer = item.ModelAnswer,
            Options = item.Options
                .OrderBy(option => option.SortOrder)
                .ThenBy(option => option.Id)
                .Select(option => new QuestionOptionDto
                {
                    Text = option.Text,
                    MatchText = option.MatchText,
                    IsCorrect = option.IsCorrect
                })
                .ToList()
        };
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

        // Same rule as the other services: the teacher's first active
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