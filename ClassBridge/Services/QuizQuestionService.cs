using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

public sealed class QuizQuestionService
{
    private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;

    public QuizQuestionService(
        IDbContextFactory<ApplicationDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    public async Task<QuizQuestionsResponse?> GetQuestionsAsync(
        ClaimsPrincipal user,
        int quizId)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        return await BuildResponseAsync(context, workspaceId, quizId);
    }

    public async Task<QuestionDetails?> GetQuestionAsync(
        ClaimsPrincipal user,
        int quizId,
        int questionId)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        return await FindDetailsAsync(
            context,
            workspaceId,
            quizId,
            questionId);
    }

    public async Task<QuestionDetails?> CreateQuestionAsync(
        ClaimsPrincipal user,
        int quizId,
        SaveQuestionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        Validate(request);

        var quizExists = await context.Quizzes.AnyAsync(quiz =>
            quiz.Id == quizId &&
            quiz.WorkspaceId == workspaceId &&
            !quiz.IsArchived);

        if (!quizExists)
        {
            return null;
        }

        await EnsureUnlockedAsync(context, quizId);

        var lastOrder = await context.QuizQuestions
            .Where(question => question.QuizId == quizId)
            .Select(question => (int?)question.SortOrder)
            .MaxAsync() ?? 0;

        var newQuestion = new QuizQuestion
        {
            WorkspaceId = workspaceId,
            QuizId = quizId,
            SortOrder = lastOrder + 1,
            CreatedAtUtc = DateTime.UtcNow
        };

        Apply(newQuestion, request);

        foreach (var option in BuildOptions(request))
        {
            newQuestion.Options.Add(option);
        }

        context.QuizQuestions.Add(newQuestion);
        await context.SaveChangesAsync();

        return await FindDetailsAsync(
            context,
            workspaceId,
            quizId,
            newQuestion.Id);
    }

    public async Task<QuestionDetails?> UpdateQuestionAsync(
        ClaimsPrincipal user,
        int quizId,
        int questionId,
        SaveQuestionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        Validate(request);

        var existing = await context.QuizQuestions
            .Include(question => question.Options)
            .FirstOrDefaultAsync(question =>
                question.Id == questionId &&
                question.QuizId == quizId &&
                question.WorkspaceId == workspaceId);

        if (existing is null)
        {
            return null;
        }

        await EnsureUnlockedAsync(context, quizId);

        Apply(existing, request);
        existing.UpdatedAtUtc = DateTime.UtcNow;

        // The options are replaced as a whole.
        context.QuizQuestionOptions.RemoveRange(existing.Options.ToList());

        foreach (var option in BuildOptions(request))
        {
            option.QuestionId = existing.Id;
            context.QuizQuestionOptions.Add(option);
        }

        await context.SaveChangesAsync();

        return await FindDetailsAsync(
            context,
            workspaceId,
            quizId,
            questionId);
    }

    public async Task<bool> DeleteQuestionAsync(
        ClaimsPrincipal user,
        int quizId,
        int questionId)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        var existing = await context.QuizQuestions
            .Include(question => question.Options)
            .FirstOrDefaultAsync(question =>
                question.Id == questionId &&
                question.QuizId == quizId &&
                question.WorkspaceId == workspaceId);

        if (existing is null)
        {
            return false;
        }

        await EnsureUnlockedAsync(context, quizId);

        context.QuizQuestionOptions.RemoveRange(existing.Options.ToList());
        context.QuizQuestions.Remove(existing);

        await context.SaveChangesAsync();

        return true;
    }

    public async Task<QuizQuestionsResponse?> MoveQuestionAsync(
        ClaimsPrincipal user,
        int quizId,
        int questionId,
        bool up)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        var questions = await context.QuizQuestions
            .Where(question =>
                question.QuizId == quizId &&
                question.WorkspaceId == workspaceId)
            .OrderBy(question => question.SortOrder)
            .ThenBy(question => question.Id)
            .ToListAsync();

        var index = questions.FindIndex(question => question.Id == questionId);

        if (index < 0)
        {
            return null;
        }

        await EnsureUnlockedAsync(context, quizId);

        var target = up ? index - 1 : index + 1;

        if (target >= 0 && target < questions.Count)
        {
            (questions[index], questions[target]) =
                (questions[target], questions[index]);
        }

        for (var position = 0; position < questions.Count; position++)
        {
            questions[position].SortOrder = position + 1;
        }

        await context.SaveChangesAsync();

        return await BuildResponseAsync(context, workspaceId, quizId);
    }

    // Once a student has attempted the quiz, its questions are locked,
    // so the marks of the students never change after they are calculated.
    private static async Task EnsureUnlockedAsync(
        ApplicationDbContext context,
        int quizId)
    {
        var hasAttempts = await context.QuizAttempts
            .AnyAsync(attempt => attempt.QuizId == quizId);

        if (hasAttempts)
        {
            throw new ValidationException(
                "This quiz already has student attempts, " +
                "so its questions can no longer be changed.");
        }
    }

    private static async Task<QuizQuestionsResponse?> BuildResponseAsync(
        ApplicationDbContext context,
        int workspaceId,
        int quizId)
    {
        var quiz = await context.Quizzes
            .AsNoTracking()
            .FirstOrDefaultAsync(item =>
                item.Id == quizId &&
                item.WorkspaceId == workspaceId &&
                !item.IsArchived);

        if (quiz is null)
        {
            return null;
        }

        var questions = await context.QuizQuestions
            .AsNoTracking()
            .Include(question => question.Options)
            .Where(question =>
                question.QuizId == quizId &&
                question.WorkspaceId == workspaceId)
            .OrderBy(question => question.SortOrder)
            .ThenBy(question => question.Id)
            .ToListAsync();

        return new QuizQuestionsResponse
        {
            QuizId = quiz.Id,
            QuizTitle = quiz.Title,
            TotalPoints = questions.Sum(question => question.Points),
            Questions = questions.Select(ToDetails).ToList()
        };
    }

    private static async Task<QuestionDetails?> FindDetailsAsync(
        ApplicationDbContext context,
        int workspaceId,
        int quizId,
        int questionId)
    {
        var question = await context.QuizQuestions
            .AsNoTracking()
            .Include(item => item.Options)
            .FirstOrDefaultAsync(item =>
                item.Id == questionId &&
                item.QuizId == quizId &&
                item.WorkspaceId == workspaceId);

        return question is null ? null : ToDetails(question);
    }

    private static void Validate(SaveQuestionRequest request)
    {
        Validator.ValidateObject(
            request,
            new ValidationContext(request),
            validateAllProperties: true);
    }

    private static void Apply(
        QuizQuestion question,
        SaveQuestionRequest request)
    {
        question.Type = request.Type;
        question.Text = request.Text.Trim();
        question.Points = request.Points;

        // The model answer is for written questions only.
        question.ModelAnswer =
            request.Type == QuestionType.Written &&
            !string.IsNullOrWhiteSpace(request.ModelAnswer)
                ? request.ModelAnswer.Trim()
                : null;
    }

    private static List<QuizQuestionOption> BuildOptions(
        SaveQuestionRequest request)
    {
        var source = request.Options ?? new List<QuestionOptionDto>();

        if (request.Type == QuestionType.TrueFalse)
        {
            var trueIsCorrect = source[0].IsCorrect;

            return new List<QuizQuestionOption>
            {
                new QuizQuestionOption
                {
                    Text = "True",
                    IsCorrect = trueIsCorrect,
                    SortOrder = 1
                },
                new QuizQuestionOption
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
            .Select((option, index) => new QuizQuestionOption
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

    private static QuestionDetails ToDetails(QuizQuestion question)
    {
        return new QuestionDetails
        {
            Id = question.Id,
            QuizId = question.QuizId,
            Type = question.Type,
            Text = question.Text,
            Points = question.Points,
            SortOrder = question.SortOrder,
            ModelAnswer = question.ModelAnswer,
            Options = question.Options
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