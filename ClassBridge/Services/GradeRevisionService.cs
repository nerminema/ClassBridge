using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

public sealed class GradeRevisionService
{
    private readonly IDbContextFactory<ApplicationDbContext> _factory;

    public GradeRevisionService(IDbContextFactory<ApplicationDbContext> factory) =>
        _factory = factory;

    public async Task<List<GradeRevisionItem>> GetAsync(
        ClaimsPrincipal user, string type, int recordId)
    {
        await using var context = await _factory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);
        var isQuiz = IsQuiz(type);

        return await context.GradeRevisions
            .AsNoTracking()
            .Where(r => r.WorkspaceId == workspaceId &&
                        (isQuiz ? r.QuizAttemptId == recordId
                                : r.HomeworkSubmissionId == recordId))
            .OrderByDescending(r => r.ChangedAtUtc)
            .Select(r => new GradeRevisionItem
            {
                OldScore = r.OldScore,
                NewScore = r.NewScore,
                Reason = r.Reason,
                ChangedAtUtc = r.ChangedAtUtc
            })
            .ToListAsync();
    }

    public async Task ReviseAsync(
        ClaimsPrincipal user, string type, int recordId, ReviseGradeRequest request)
    {
        await using var context = await _factory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);
        var reason = request.Reason?.Trim() ?? string.Empty;

        if (reason.Length is 0 or > 1000)
        {
            throw new ValidationException("Write a reason (up to 1000 characters).");
        }

        var revision = new GradeRevision
        {
            WorkspaceId = workspaceId,
            NewScore = request.NewScore,
            Reason = reason,
            ChangedByUserId = user.FindFirstValue(ClaimTypes.NameIdentifier)!,
            ChangedAtUtc = DateTime.UtcNow
        };

        if (IsQuiz(type))
        {
            var attempt = await context.QuizAttempts.FirstOrDefaultAsync(a =>
                a.Id == recordId && a.WorkspaceId == workspaceId &&
                a.PublishedAtUtc != null && a.Score != null)
                ?? throw new ValidationException("Published grade not found.");

            Check(request.NewScore, attempt.Score!.Value, attempt.MaxScore);

            revision.QuizAttemptId = attempt.Id;
            revision.OldScore = attempt.Score.Value;
            attempt.Score = request.NewScore;
            attempt.UpdatedAtUtc = revision.ChangedAtUtc;
        }
        else
        {
            var submission = await context.HomeworkSubmissions
                .Include(s => s.Assignment)
                .FirstOrDefaultAsync(s =>
                    s.Id == recordId && s.WorkspaceId == workspaceId &&
                    s.PublishedAtUtc != null && s.Score != null)
                ?? throw new ValidationException("Published grade not found.");

            Check(request.NewScore, submission.Score!.Value, submission.Assignment.MaxScore);

            revision.HomeworkSubmissionId = submission.Id;
            revision.OldScore = submission.Score.Value;
            submission.Score = request.NewScore;
            submission.UpdatedAtUtc = revision.ChangedAtUtc;
        }

        context.GradeRevisions.Add(revision);

        // The new score and its history are saved together.
        await context.SaveChangesAsync();
    }

    private static void Check(decimal newScore, decimal oldScore, decimal max)
    {
        if (newScore < 0 || newScore > max || decimal.Round(newScore, 2) != newScore)
        {
            throw new ValidationException(
                $"Score must be between 0 and {max:0.##}, with up to 2 decimals.");
        }

        if (newScore == oldScore)
        {
            throw new ValidationException("The new score is the same as the current one.");
        }
    }

    private static bool IsQuiz(string type) =>
        type.Equals("Quiz", StringComparison.OrdinalIgnoreCase) ? true
        : type.Equals("Homework", StringComparison.OrdinalIgnoreCase) ? false
        : throw new ValidationException("Unknown grade type.");

    private static async Task<int> GetWorkspaceIdAsync(
        ApplicationDbContext context, ClaimsPrincipal user)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);

        if (userId is null || !user.IsInRole(AppRoles.Teacher))
        {
            throw new UnauthorizedAccessException();
        }

        return await context.Workspaces
            .Where(w => w.IsActive && w.OwnerUserId == userId &&
                        w.Members.Any(m => m.UserId == userId && m.IsActive))
            .OrderBy(w => w.Id)
            .Select(w => (int?)w.Id)
            .FirstOrDefaultAsync()
            ?? throw new UnauthorizedAccessException();
    }
}