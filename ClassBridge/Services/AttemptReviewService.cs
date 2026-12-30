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

        return await WithRecordingAsync(context,
            Build(attempt, await LoadQuestionsAsync(context, attempt.QuizId)));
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
                // Keep the mark given when the attempt was submitted.
                answer.PointsAwarded ??= AutoScore(question, Parse(answer.AnswerJson));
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

            // The student sees the result as soon as the teacher finishes marking it.
            // "Publish at close" keeps its promise until the quiz has closed.
            if (attempt.Quiz.Marking != QuizMarking.AutoAtClose || attempt.Quiz.AvailableUntilUtc <= now)
            {
                attempt.PublishedAtUtc ??= now;
            }
        }

        await context.SaveChangesAsync();

        return await WithRecordingAsync(context, Build(attempt, questions));
    }

    private static async Task<AttemptReviewDetails> WithRecordingAsync(
        ApplicationDbContext context,
        AttemptReviewDetails details)
    {
        if (details.CameraRequired)
        {
            details.RecordedSeconds = await QuizRecordingService.RecordedSecondsAsync(
                context, details.AttemptId);
        }

        return details;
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
                : null,
            LeaveCount = attempt.LeaveCount,
            AwaySeconds = attempt.AwaySeconds,
            Flagged = attempt.FlaggedAtUtc is not null,
            CameraRequired = attempt.CameraRequired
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
                    : answer.PointsAwarded ?? AutoScore(question, data!),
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
            // An option written "include: word" accepts any answer that has
            // the word or is close to the sentence; any other option must
            // match exactly.
            QuestionType.FillBlank =>
                options.Any(o => AnswerMatcher.TermOf(o.Text) is { } term
                    ? AnswerMatcher.Matches(data.Text, term, question.Text)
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

    // Written questions with "include:" lines are marked without anyone:
    // each include found in the student's text is worth an equal share of
    // the points (2 includes on a 2 point question: 1 point each). Null
    // means there are no include lines, so the teacher marks it.
    // On an automatically marked quiz, a written question without includes
    // is marked against the lines of its model answer, and one with
    // nothing to compare gets zero, so no answer waits for the teacher.
    internal static decimal? AutoScoreWritten(
        QuizQuestion question,
        QuizAnswerData data,
        bool automatic = false)
    {
        var terms = TermsForMarking(question.ModelAnswer, automatic);

        if (terms.Count == 0)
        {
            return automatic ? 0 : null;
        }

        var found = terms.Count(term =>
            AnswerMatcher.Matches(data.Text, term, question.Text));

        // Marks have at most 2 decimals; a share is never rounded up.
        return found == terms.Count
            ? question.Points
            : Math.Round(question.Points * found / terms.Count, 2, MidpointRounding.ToZero);
    }

    internal static List<string> TermsForMarking(string? modelAnswer, bool automatic)
    {
        var terms = AnswerMatcher.TermsOf(modelAnswer);

        return terms.Count > 0 || !automatic
            ? terms
            : AnswerMatcher.TermsOf(AnswerMatcher.WithInclude(modelAnswer, int.MaxValue));
    }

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
            // The model answer, then each include as "✓ word" instead of
            // the raw "include:" lines.
            QuestionType.Written => string.Join("\n",
                new[] { IncludeLines.Split(question.ModelAnswer).Text }
                    .Where(text => text.Length > 0)
                    .Concat(AnswerMatcher.TermsOf(question.ModelAnswer).Select(term => "✓ " + term))),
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
        // The teacher, or an assistant of the quiz's group.
        var scope = await StaffAccess.ResolveAsync(context, user);
        var workspaceId = scope.WorkspaceId;
        var all = scope.IsOwner;
        var groups = scope.GroupIds;

        return await context.QuizAttempts
            .Include(a => a.Quiz)
            .Include(a => a.Student)
            .Include(a => a.Answers)
            .FirstOrDefaultAsync(a => a.Id == attemptId && a.WorkspaceId == workspaceId &&
                                      (all || groups.Contains(a.Quiz.GroupId ?? 0)));
    }
}