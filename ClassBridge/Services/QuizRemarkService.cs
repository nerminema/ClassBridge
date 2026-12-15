using System.Security.Claims;
using System.Text.Json;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// Marks every submitted attempt of a quiz again with the current marking
// rules, for example after an include was fixed or the matching improved.
//
//   - Choice, blank, matching and ordering answers are marked again.
//   - Written answers with includes (or any written answer on an
//     automatically marked quiz) are marked again from the includes.
//   - Written answers without includes on a teacher-marked quiz keep the
//     teacher's mark, or keep waiting for it.
//
// A published mark that changes is kept in the grade history.
public sealed class QuizRemarkService
{
    public const string Reason = "Re-marked automatically with the latest marking rules.";

    private readonly IDbContextFactory<ApplicationDbContext> _factory;

    public QuizRemarkService(IDbContextFactory<ApplicationDbContext> factory) =>
        _factory = factory;

    // Null when the quiz is not in the workspace. Only the teacher or an
    // assistant of the quiz's group may re-mark it.
    public async Task<QuizRemarkResult?> RemarkAsync(
        ClaimsPrincipal user,
        int quizId,
        bool apply)
    {
        await using var context = await _factory.CreateDbContextAsync();

        var scope = await StaffAccess.ForQuizAsync(context, user, quizId);
        var workspaceId = scope.WorkspaceId;
        var userId = scope.UserId;

        var quiz = await context.Quizzes
            .AsNoTracking()
            .FirstOrDefaultAsync(q =>
                q.Id == quizId && q.WorkspaceId == workspaceId && !q.IsArchived);

        if (quiz is null)
        {
            return null;
        }

        var questions = await context.QuizQuestions
            .AsNoTracking()
            .Include(q => q.Options)
            .Where(q => q.QuizId == quizId)
            .ToListAsync();

        var attempts = await context.QuizAttempts
            .Include(a => a.Answers)
            .Include(a => a.Student)
            .Where(a => a.QuizId == quizId &&
                        a.WorkspaceId == workspaceId &&
                        a.Status != AttemptStatus.InProgress)
            .OrderBy(a => a.Student.FullName)
            .ThenBy(a => a.AttemptNumber)
            .ToListAsync();

        var now = DateTime.UtcNow;
        var result = new QuizRemarkResult { Applied = apply, Checked = attempts.Count };

        foreach (var attempt in attempts)
        {
            var oldScore = attempt.Score;
            var oldStatus = attempt.Status;

            if (!Remark(attempt, questions, quiz.Marking, now))
            {
                continue;
            }

            result.Changes.Add(new QuizRemarkChange
            {
                AttemptId = attempt.Id,
                StudentName = attempt.Student.FullName,
                AttemptNumber = attempt.AttemptNumber,
                MaxScore = attempt.MaxScore,
                OldScore = oldScore,
                NewScore = attempt.Score,
                OldStatus = oldStatus,
                NewStatus = attempt.Status,
                Published = attempt.PublishedAtUtc is not null
            });

            if (apply && attempt.PublishedAtUtc is not null &&
                oldScore is { } before && attempt.Score is { } after && before != after)
            {
                context.GradeRevisions.Add(new GradeRevision
                {
                    WorkspaceId = workspaceId,
                    QuizAttemptId = attempt.Id,
                    OldScore = before,
                    NewScore = after,
                    Reason = Reason,
                    ChangedByUserId = userId,
                    ChangedAtUtc = now
                });
            }
        }

        // The check changes nothing: the tracked attempts are dropped.
        if (apply)
        {
            await context.SaveChangesAsync();
        }

        return result;
    }

    // Marks one submitted attempt again. True when its score, status or any
    // answer's points changed.
    internal static bool Remark(
        QuizAttempt attempt,
        List<QuizQuestion> questions,
        QuizMarking marking,
        DateTime now)
    {
        var automatic = marking != QuizMarking.Teacher;
        var changed = false;
        decimal total = 0;
        var waiting = false;

        foreach (var question in questions)
        {
            var answer = attempt.Answers.FirstOrDefault(a => a.QuestionId == question.Id);

            if (answer is null)
            {
                continue; // Not answered: zero.
            }

            var data = Read(answer.AnswerJson);

            // Null: a written answer only the teacher can mark, so the mark
            // already given (or still missing) stays.
            var points = data is null
                ? answer.PointsAwarded
                : question.Type == QuestionType.Written
                    ? AttemptReviewService.AutoScoreWritten(question, data, automatic) ?? answer.PointsAwarded
                    : AttemptReviewService.AutoScore(question, data);

            if (points != answer.PointsAwarded)
            {
                answer.PointsAwarded = points;
                changed = true;
            }

            if (points is { } value)
            {
                total += value;
            }
            else
            {
                waiting = true;
            }
        }

        var status = waiting ? AttemptStatus.AwaitingMarking : AttemptStatus.Graded;
        decimal? score = waiting ? null : total;

        if (status != attempt.Status || score != attempt.Score)
        {
            changed = true;
        }

        attempt.Status = status;
        attempt.Score = score;

        if (changed)
        {
            attempt.UpdatedAtUtc = now;
        }

        if (status == AttemptStatus.Graded)
        {
            attempt.GradedAtUtc ??= now;

            if (marking == QuizMarking.AutoOnSubmit)
            {
                attempt.PublishedAtUtc ??= now;
            }
        }

        return changed;
    }

    // Null for an answer that cannot be read; its mark is left alone.
    private static QuizAnswerData? Read(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<QuizAnswerData>(json, JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
