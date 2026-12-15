using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

public sealed class QuizPublishService
{
    private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;

    public QuizPublishService(
        IDbContextFactory<ApplicationDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    public async Task<QuizPreview?> GetPreviewAsync(
        ClaimsPrincipal user,
        int id)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var quiz = await FindOwnedQuizAsync(context, user, id);

        if (quiz is null)
        {
            return null;
        }

        var questions = await LoadQuestionsAsync(context, quiz);

        return BuildPreview(quiz, questions, DateTime.UtcNow);
    }

    public async Task<QuizPreview?> SetPublishedAsync(
        ClaimsPrincipal user,
        int id,
        bool publish)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var quiz = await FindOwnedQuizAsync(context, user, id);

        if (quiz is null)
        {
            return null;
        }

        var questions = await LoadQuestionsAsync(context, quiz);
        var now = DateTime.UtcNow;

        if (quiz.IsPublished != publish)
        {
            if (publish)
            {
                var issues = GetPublishIssues(quiz, questions, now);

                if (issues.Count > 0)
                {
                    throw new ValidationException(string.Join(" ", issues));
                }
            }
            else if (!CanUnpublish(quiz, now))
            {
                // SCR-50: also refuse when the quiz has attempts.
                throw new ValidationException(
                    "The quiz has already started, so it cannot be unpublished.");
            }

            quiz.IsPublished = publish;
            quiz.UpdatedAtUtc = now;

            await context.SaveChangesAsync();
        }

        return BuildPreview(quiz, questions, now);
    }

    private static bool CanUnpublish(Quiz quiz, DateTime now) =>
        quiz.IsPublished && now < quiz.AvailableFromUtc;

    private static async Task<Quiz?> FindOwnedQuizAsync(
        ApplicationDbContext context,
        ClaimsPrincipal user,
        int id)
    {
        var workspaceId = await GetWorkspaceIdAsync(context, user);

        return await context.Quizzes
            .FirstOrDefaultAsync(quiz =>
                quiz.Id == id &&
                quiz.WorkspaceId == workspaceId &&
                !quiz.IsArchived);
    }

    private static async Task<List<QuestionDetails>> LoadQuestionsAsync(
        ApplicationDbContext context,
        Quiz quiz)
    {
        var questions = await context.QuizQuestions
            .AsNoTracking()
            .Include(question => question.Options)
            .Where(question =>
                question.QuizId == quiz.Id &&
                question.WorkspaceId == quiz.WorkspaceId)
            .OrderBy(question => question.SortOrder)
            .ThenBy(question => question.Id)
            .ToListAsync();

        return questions.Select(ToQuestion).ToList();
    }

    private static QuizPreview BuildPreview(
        Quiz quiz,
        List<QuestionDetails> questions,
        DateTime now)
    {
        var issues = quiz.IsPublished
            ? new List<string>()
            : GetPublishIssues(quiz, questions, now);

        return new QuizPreview
        {
            Quiz = ToDetails(quiz),
            Questions = questions,
            TotalPoints = questions.Sum(question => question.Points),
            Issues = issues,
            CanPublish = !quiz.IsPublished && issues.Count == 0,
            CanUnpublish = CanUnpublish(quiz, now)
        };
    }

    private static List<string> GetPublishIssues(
        Quiz quiz,
        List<QuestionDetails> questions,
        DateTime now)
    {
        var issues = new List<string>();

        if (string.IsNullOrWhiteSpace(quiz.Title))
        {
            issues.Add("The quiz needs a title.");
        }

        if (quiz.AvailableUntilUtc <= quiz.AvailableFromUtc)
        {
            issues.Add("The end time must be after the start time.");
        }

        if (quiz.AvailableUntilUtc <= now)
        {
            issues.Add("The end time has already passed.");
        }

        if (quiz.DurationMinutes is < 1 or > 600)
        {
            issues.Add("Duration must be between 1 and 600 minutes.");
        }

        if (quiz.MaxAttempts is < 1 or > 100)
        {
            issues.Add("Attempts must be between 1 and 100, or empty.");
        }

        if (quiz.PassingPercent is < 0 or > 100)
        {
            issues.Add("Passing score must be between 0 and 100.");
        }

        if (questions.Count == 0)
        {
            issues.Add("Add at least one question.");
        }

        for (var i = 0; i < questions.Count; i++)
        {
            var question = questions[i];

            // The same rules used when the question was saved.
            var request = new SaveQuestionRequest
            {
                Type = question.Type,
                Text = question.Text,
                Points = question.Points,
                ModelAnswer = question.ModelAnswer,
                Options = question.Options
            };

            var results = new List<ValidationResult>();

            if (!Validator.TryValidateObject(
                    request,
                    new ValidationContext(request),
                    results,
                    validateAllProperties: true))
            {
                issues.AddRange(results.Select(result =>
                    $"Question {i + 1}: {result.ErrorMessage}"));
            }

            // Automatic marking needs something to compare written answers with.
            if (quiz.Marking != QuizMarking.Teacher &&
                question.Type == QuestionType.Written &&
                AttemptReviewService.TermsForMarking(question.ModelAnswer, automatic: true).Count == 0)
            {
                issues.Add($"Question {i + 1}: automatic marking needs a model answer or includes.");
            }
        }

        return issues;
    }

    private static QuizDetails ToDetails(Quiz quiz)
    {
        return new QuizDetails
        {
            Id = quiz.Id,
            GroupId = quiz.GroupId,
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

    private static QuestionDetails ToQuestion(QuizQuestion question)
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