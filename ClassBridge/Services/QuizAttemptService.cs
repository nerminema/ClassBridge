using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

public sealed class QuizAttemptService
{
    private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;

    public QuizAttemptService(
        IDbContextFactory<ApplicationDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    public async Task<QuizAttemptsResponse?> GetAttemptsAsync(
        ClaimsPrincipal user,
        int quizId)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        // The teacher, or an assistant of the quiz's group.
        var workspaceId = (await StaffAccess.ForQuizAsync(context, user, quizId)).WorkspaceId;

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

        // A group quiz is expected from the group's students; a quiz
        // without a group from every student in the workspace.
        var students = await GroupAccess
            .ExpectedStudents(context, workspaceId, quiz.GroupId)
            .AsNoTracking()
            .OrderBy(student => student.FullName)
            .Select(student => new
            {
                student.Id,
                student.StudentCode,
                student.FullName
            })
            .ToListAsync();

        var attempts = await context.QuizAttempts
            .AsNoTracking()
            .Where(attempt =>
                attempt.QuizId == quizId &&
                attempt.WorkspaceId == workspaceId)
            .ToListAsync();

        // How much camera recording each attempt has.
        var recorded = await context.QuizRecordings
            .Where(recording =>
                recording.Attempt.QuizId == quizId &&
                recording.Attempt.WorkspaceId == workspaceId)
            .GroupBy(recording => recording.AttemptId)
            .Select(group => new
            {
                AttemptId = group.Key,
                Milliseconds = group.Sum(recording => (long)recording.DurationMs)
            })
            .ToDictionaryAsync(item => item.AttemptId, item => item.Milliseconds);

        var byStudent = attempts
            .GroupBy(attempt => attempt.StudentId)
            .ToDictionary(
                group => group.Key,
                group => group
                    .OrderBy(attempt => attempt.AttemptNumber)
                    .ToList());

        var now = DateTime.UtcNow;

        var isOpen =
            quiz.IsPublished &&
            now >= quiz.AvailableFromUtc &&
            now <= quiz.AvailableUntilUtc;

        var rows = new List<StudentAttemptsRow>();

        foreach (var student in students)
        {
            byStudent.TryGetValue(student.Id, out var studentAttempts);
            studentAttempts ??= new List<QuizAttempt>();

            var official = PickOfficialAttempt(studentAttempts);

            rows.Add(new StudentAttemptsRow
            {
                StudentId = student.Id,
                StudentCode = student.StudentCode,
                StudentName = student.FullName,
                State = GetState(quiz, studentAttempts, isOpen),
                BestScore = official?.Score,
                BestPercent = official is null ? null : PercentOf(official),
                Attempts = studentAttempts
                    .Select(attempt => new AttemptListItem
                    {
                        AttemptId = attempt.Id,
                        AttemptNumber = attempt.AttemptNumber,
                        Status = attempt.Status,
                        StartedAtUtc = attempt.StartedAtUtc,
                        SubmittedAtUtc = attempt.SubmittedAtUtc,
                        MaxScore = attempt.MaxScore,
                        Score = attempt.Score,
                        Percent = PercentOf(attempt),
                        Passed = attempt.Status == AttemptStatus.Graded
                            ? IsPassed(attempt)
                            : null,
                        LeaveCount = attempt.LeaveCount,
                        AwaySeconds = attempt.AwaySeconds,
                        Flagged = attempt.FlaggedAtUtc is not null,
                        CameraRequired = attempt.CameraRequired,
                        RecordedSeconds = QuizRecordingService.ToSeconds(
                            recorded.GetValueOrDefault(attempt.Id))
                    })
                    .ToList()
            });
        }

        return new QuizAttemptsResponse
        {
            QuizId = quiz.Id,
            QuizTitle = quiz.Title,
            MaxAttempts = quiz.MaxAttempts,
            PassingPercent = quiz.PassingPercent,
            NotStartedCount =
                rows.Count(row => row.State == AttemptSummaryState.NotStarted),
            InProgressCount =
                rows.Count(row => row.State == AttemptSummaryState.InProgress),
            AwaitingMarkingCount =
                rows.Count(row => row.State == AttemptSummaryState.AwaitingMarking),
            PassedCount =
                rows.Count(row => row.State == AttemptSummaryState.Passed),
            RetakeAvailableCount =
                rows.Count(row => row.State == AttemptSummaryState.RetakeAvailable),
            FailedCount = rows.Count(row =>
                row.State == AttemptSummaryState.NoAttemptsLeft ||
                row.State == AttemptSummaryState.QuizClosed),
            Students = rows
        };
    }

    // Final score policy (still an open decision in the design):
    // the official attempt is the best graded attempt.
    private static QuizAttempt? PickOfficialAttempt(
        IEnumerable<QuizAttempt> attempts)
    {
        return attempts
            .Where(attempt =>
                attempt.Status == AttemptStatus.Graded &&
                attempt.Score.HasValue)
            .OrderByDescending(attempt => PercentOf(attempt) ?? 0)
            .ThenBy(attempt => attempt.AttemptNumber)
            .FirstOrDefault();
    }

    private static AttemptSummaryState GetState(
        Quiz quiz,
        List<QuizAttempt> attempts,
        bool isOpen)
    {
        if (attempts.Any(attempt => attempt.Status == AttemptStatus.InProgress))
        {
            return AttemptSummaryState.InProgress;
        }

        if (attempts.Any(attempt =>
                attempt.Status == AttemptStatus.AwaitingMarking))
        {
            return AttemptSummaryState.AwaitingMarking;
        }

        if (attempts.Count == 0)
        {
            return AttemptSummaryState.NotStarted;
        }

        if (attempts.Any(IsPassed))
        {
            return AttemptSummaryState.Passed;
        }

        // The student failed every attempt. A retake opens by itself
        // when attempts remain and the quiz is still open.
        if (quiz.MaxAttempts is { } max && attempts.Count >= max)
        {
            return AttemptSummaryState.NoAttemptsLeft;
        }

        if (!isOpen)
        {
            return AttemptSummaryState.QuizClosed;
        }

        return AttemptSummaryState.RetakeAvailable;
    }

    private static decimal? PercentOf(QuizAttempt attempt)
    {
        if (attempt.Score is not { } score || attempt.MaxScore <= 0)
        {
            return null;
        }

        return Math.Round(score / attempt.MaxScore * 100, 1);
    }

    private static bool IsPassed(QuizAttempt attempt)
    {
        return attempt.Status == AttemptStatus.Graded &&
               PercentOf(attempt) is { } percent &&
               percent >= attempt.PassingPercent;
    }

}