using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// Makes quiz results visible to students: by hand (the Publish results
// button for the group's teacher and assistants) or automatically once the
// quiz has closed.
public sealed class QuizResultsService
{
    private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;

    public QuizResultsService(
        IDbContextFactory<ApplicationDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    // Null when the quiz is not in this group or the user is not a teacher
    // or assistant of it.
    public async Task<PublishQuizResultsResult?> PublishAsync(
        ClaimsPrincipal user,
        int groupId,
        int quizId)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? throw new UnauthorizedAccessException();

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var quiz = await context.Quizzes
            .AsNoTracking()
            .FirstOrDefaultAsync(item =>
                item.Id == quizId &&
                item.GroupId == groupId &&
                !item.IsArchived);

        if (quiz is null)
        {
            return null;
        }

        var role = await context.GroupMembers
            .AsNoTracking()
            .Where(member =>
                member.GroupId == groupId &&
                member.UserId == userId &&
                member.Status == GroupMemberStatus.Active &&
                (!member.Group.IsArchived ||
                 member.Group.OwnerUserId == userId))
            .Select(member => (GroupRole?)member.Role)
            .FirstOrDefaultAsync();

        if (!GroupAccess.IsStaff(role))
        {
            return null;
        }

        var now = DateTime.UtcNow;

        // Students who never came back still have an attempt to close.
        await CloseExpiredAttemptsAsync(context, quiz, now);

        var published = await context.QuizAttempts
            .Where(attempt =>
                attempt.QuizId == quizId &&
                attempt.Status == AttemptStatus.Graded &&
                attempt.PublishedAtUtc == null)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(attempt => attempt.PublishedAtUtc, now));

        var waiting = await context.QuizAttempts
            .CountAsync(attempt =>
                attempt.QuizId == quizId &&
                attempt.Status != AttemptStatus.Graded);

        return new PublishQuizResultsResult
        {
            Published = published,
            Waiting = waiting
        };
    }

    // Run by the background worker: for every quiz that has closed, close
    // what is still open and publish what is graded.
    public static async Task<int> PublishClosedQuizzesAsync(
        IDbContextFactory<ApplicationDbContext> contextFactory,
        DateTime now)
    {
        await using var context = await contextFactory.CreateDbContextAsync();

        var quizzes = await context.Quizzes
            .Where(quiz =>
                quiz.AvailableUntilUtc <= now &&
                context.QuizAttempts.Any(attempt =>
                    attempt.QuizId == quiz.Id &&
                    (attempt.Status == AttemptStatus.InProgress ||
                     (attempt.Status == AttemptStatus.Graded &&
                      attempt.PublishedAtUtc == null))))
            .ToListAsync();

        var total = 0;

        foreach (var quiz in quizzes)
        {
            await CloseExpiredAttemptsAsync(context, quiz, now);

            total += await context.QuizAttempts
                .Where(attempt =>
                    attempt.QuizId == quiz.Id &&
                    attempt.Status == AttemptStatus.Graded &&
                    attempt.PublishedAtUtc == null)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(attempt => attempt.PublishedAtUtc, now));
        }

        return total;
    }

    private static async Task CloseExpiredAttemptsAsync(
        ApplicationDbContext context,
        Quiz quiz,
        DateTime now)
    {
        var open = await context.QuizAttempts
            .Include(attempt => attempt.Answers)
            .Where(attempt =>
                attempt.QuizId == quiz.Id &&
                attempt.Status == AttemptStatus.InProgress)
            .ToListAsync();

        var expired = open
            .Where(attempt => now > StudentWorkService.DeadlineOf(
                                  attempt.StartedAtUtc, quiz) +
                              StudentWorkService.Grace)
            .ToList();

        if (expired.Count == 0)
        {
            return;
        }

        var questions = await context.QuizQuestions
            .AsNoTracking()
            .Include(question => question.Options)
            .Where(question => question.QuizId == quiz.Id)
            .ToListAsync();

        foreach (var attempt in expired)
        {
            StudentWorkService.CloseAttempt(
                attempt,
                questions,
                StudentWorkService.DeadlineOf(attempt.StartedAtUtc, quiz),
                now,
                quiz.Marking);
        }

        await context.SaveChangesAsync();
    }
}
