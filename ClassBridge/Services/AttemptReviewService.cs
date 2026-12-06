using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.Json;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

public sealed class AttemptReviewService
{
    private readonly IDbContextFactory<ApplicationDbContext> _factory;

    public AttemptReviewService(IDbContextFactory<ApplicationDbContext> factory) =>
        _factory = factory;

    public async Task<AttemptReviewDetails?> GetAsync(ClaimsPrincipal user, int attemptId)
    {
        await using var context = await _factory.CreateDbContextAsync();

        var attempt = await FindAttemptAsync(context, user, attemptId);

        if (attempt is null)
        {
            return null;
        }

        return Build(attempt, await LoadQuestionsAsync(context, attempt.QuizId));
    }

    public async Task<AttemptReviewDetails?> SaveAsync(
        ClaimsPrincipal user,
        int attemptId,
        SaveMarksRequest request)
    {
        await using var context = await _factory.CreateDbContextAsync();

        var attempt = await FindAttemptAsync(context, user, attemptId);

        if (attempt is null)
        {
            return null;
        }

        // Changing a final grade belongs to SCR-56 (revision history).
        if (attempt.Status != AttemptStatus.AwaitingMarking)
        {
            throw new ValidationException("Only attempts awaiting marking can be marked.");
        }

        var questions = await LoadQuestionsAsync(context, attempt.QuizId);

        foreach (var mark in request.Marks ?? [])
        {
            var question = questions.FirstOrDefault(q => q.Id == mark.QuestionId);
            var answer = attempt.Answers.FirstOrDefault(a => a.QuestionId == mark.QuestionId);

            if (question is null || answer is null || question.Type != QuestionType.Written)
            {
                throw new ValidationException("Only answered written questions can be marked.");
            }

            if (mark.Points is { } points &&
                (points < 0 || points > question.Points || decimal.Round(points, 2) != points))
            {
                throw new ValidationException(
                    $"Marks must be between 0 and {question.Points:0.##}, with up to 2 decimals.");
            }

            if (mark.Feedback?.Length > 4000)
            {
                throw new ValidationException("Feedback cannot exceed 4000 characters.");
            }

            answer.PointsAwarded = mark.Points;
            answer.TeacherFeedback = string.IsNullOrWhiteSpace(mark.Feedback)
                ? null
                : mark.Feedback.Trim();
        }

        decimal total = 0;
        var complete = true;

        foreach (var question in questions)
        {
            var answer = attempt.Answers.FirstOrDefault(a => a.QuestionId == question.Id);

            if (answer is null)
            {
                continue; // Not answered: zero.
            }

            if (question.Type != QuestionType.Written)
            {
                answer.PointsAwarded = AutoScore(question, Parse(answer.AnswerJson));
            }

            if (answer.PointsAwarded is { } awarded)
            {
                total += awarded;
            }
            else
            {
                complete = false;
            }
        }

        var now = DateTime.UtcNow;
        attempt.UpdatedAtUtc = now;

        if (complete)
        {
            attempt.Score = total;
            attempt.Status = AttemptStatus.Graded;
            attempt.GradedAtUtc = now;
        }

        await context.SaveChangesAsync();

        return Build(attempt, questions);
    }

    private static AttemptReviewDetails Build(QuizAttempt attempt, List<QuizQuestion> questions)
    {
        var result = new AttemptReviewDetails
        {
            AttemptId = attempt.Id,
            QuizId = attempt.QuizId,
            QuizTitle = attempt.Quiz.Title,
            StudentName = attempt.Student.FullName,
            StudentCode = attempt.Student.StudentCode,
            AttemptNumber = attempt.AttemptNumber,
            Status = attempt.Status,
            MaxScore = attempt.MaxScore,
            Score = attempt.Score,
            Passed = attempt.Status == AttemptStatus.Graded &&
                     attempt.Score is { } score && attempt.MaxScore > 0
                ? Math.Round(score / attempt.MaxScore * 100, 1) >= attempt.PassingPercent
                : null
        };

        foreach (var question in questions)
        {
            var answer = attempt.Answers.FirstOrDefault(a => a.QuestionId == question.Id);
            var data = answer is null ? null : Parse(answer.AnswerJson);
            var written = question.Type == QuestionType.Written;

            result.Answers.Add(new ReviewAnswer
            {
                QuestionId = question.Id,
                QuestionText = question.Text,
                Points = question.Points,
                StudentAnswer = data is null ? "(no answer)" : Describe(question, data),
                CorrectAnswer = Correct(question),
                NeedsMark = written && answer is not null,
                PointsAwarded = answer is null ? 0
                    : written ? answer.PointsAwarded
                    : AutoScore(question, data!),
                Feedback = answer?.TeacherFeedback
            });
        }

        return result;
    }

    private static QuizAnswerData Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<QuizAnswerData>(json, JsonSerializerOptions.Web)
                   ?? new QuizAnswerData();
        }
        catch (JsonException)
        {
            throw new ValidationException("A saved answer has an invalid format.");
        }
    }

    // All or nothing. Also used when a student submits an attempt.
    internal static decimal AutoScore(QuizQuestion question, QuizAnswerData data)
    {
        var options = question.Options.OrderBy(o => o.SortOrder).ToList();

        var correct = question.Type switch
        {
            QuestionType.SingleChoice or QuestionType.MultipleChoice or QuestionType.TrueFalse =>
                options.Where(o => o.IsCorrect).Select(o => o.Id).ToHashSet()
                    .SetEquals(data.OptionIds ?? []),
            // An option written "include: word" accepts any answer that
            // contains the word; any other option must match exactly.
            QuestionType.FillBlank =>
                options.Any(o => IncludeTerm(o.Text) is { } term
                    ? Contains(data.Text, term)
                    : Normalize(o.Text) == Normalize(data.Text)),
            QuestionType.Matching =>
                options.All(o => data.Matches is not null &&
                    data.Matches.TryGetValue(o.Id, out var value) &&
                    Normalize(value) == Normalize(o.MatchText)),
            QuestionType.Ordering =>
                options.Select(o => o.Id).SequenceEqual(data.Order ?? []),
            _ => false
        };

        return correct ? question.Points : 0;
    }

    // Written questions: when the model answer has "include: word" lines
    // and the student's text contains every one of them, the answer gets
    // full marks without anyone marking it. Null means it needs a person
    // (no include lines, or one of them is missing).
    internal static decimal? AutoScoreWritten(
        QuizQuestion question,
        QuizAnswerData data)
    {
        var terms = IncludeTerms(question.ModelAnswer);

        return terms.Count > 0 && terms.All(term => Contains(data.Text, term))
            ? question.Points
            : null;
    }

    private static List<string> IncludeTerms(string? text) =>
        (text ?? string.Empty)
            .Split('\n')
            .Select(IncludeTerm)
            .OfType<string>()
            .ToList();

    // "include: *word*" and "include: word" both mean the word.
    private static string? IncludeTerm(string? line)
    {
        const string prefix = "include:";

        var trimmed = line?.Trim();

        if (trimmed is null ||
            !trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var term = trimmed[prefix.Length..].Trim().Trim('*').Trim();

        return term.Length == 0 ? null : term;
    }

    private static bool Contains(string? answer, string term) =>
        Normalize(answer).Contains(Normalize(term), StringComparison.Ordinal);

    private static string Normalize(string? text) =>
        string.Join(' ', (text ?? string.Empty)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .ToUpperInvariant();

    private static string Describe(QuizQuestion question, QuizAnswerData data)
    {
        string TextOf(int id) =>
            question.Options.FirstOrDefault(o => o.Id == id)?.Text ?? "?";

        var text = question.Type switch
        {
            QuestionType.FillBlank or QuestionType.Written => data.Text,
            QuestionType.Matching => string.Join("\n",
                (data.Matches ?? []).Select(m => $"{TextOf(m.Key)} = {m.Value}")),
            QuestionType.Ordering => string.Join("\n", (data.Order ?? []).Select(TextOf)),
            _ => string.Join("\n", (data.OptionIds ?? []).Select(TextOf))
        };

        return string.IsNullOrWhiteSpace(text) ? "(no answer)" : text;
    }

    private static string Correct(QuizQuestion question)
    {
        var options = question.Options.OrderBy(o => o.SortOrder).ToList();

        return question.Type switch
        {
            QuestionType.Written => question.ModelAnswer ?? string.Empty,
            QuestionType.Matching => string.Join("\n", options.Select(o => $"{o.Text} = {o.MatchText}")),
            QuestionType.Ordering or QuestionType.FillBlank =>
                string.Join("\n", options.Select(o => o.Text)),
            _ => string.Join("\n", options.Where(o => o.IsCorrect).Select(o => o.Text))
        };
    }

    private static Task<List<QuizQuestion>> LoadQuestionsAsync(ApplicationDbContext context, int quizId) =>
        context.QuizQuestions
            .Include(q => q.Options)
            .Where(q => q.QuizId == quizId)
            .OrderBy(q => q.SortOrder)
            .ThenBy(q => q.Id)
            .ToListAsync();

    private static async Task<QuizAttempt?> FindAttemptAsync(
        ApplicationDbContext context,
        ClaimsPrincipal user,
        int attemptId)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);

        if (userId is null || !user.IsInRole(AppRoles.Teacher))
        {
            throw new UnauthorizedAccessException();
        }

        var workspaceId = await context.Workspaces
            .Where(w => w.IsActive && w.OwnerUserId == userId &&
                        w.Members.Any(m => m.UserId == userId && m.IsActive))
            .OrderBy(w => w.Id)
            .Select(w => (int?)w.Id)
            .FirstOrDefaultAsync()
            ?? throw new UnauthorizedAccessException();

        return await context.QuizAttempts
            .Include(a => a.Quiz)
            .Include(a => a.Student)
            .Include(a => a.Answers)
            .FirstOrDefaultAsync(a => a.Id == attemptId && a.WorkspaceId == workspaceId);
    }
}