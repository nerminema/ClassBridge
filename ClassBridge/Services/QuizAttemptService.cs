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

        var workspaceId = await GetWorkspaceIdAsync(context, user);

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

        // For now every active student in the workspace is expected
        // to take every quiz. This will be narrowed to the quiz group
        // once groups are linked.
        var students = await context.Students
            .AsNoTracking()
            .Where(student =>
                student.WorkspaceId == workspaceId &&
                !student.IsArchived)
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
                            : null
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