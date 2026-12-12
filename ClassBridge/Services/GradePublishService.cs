using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

public sealed class GradePublishService
{
    private readonly IDbContextFactory<ApplicationDbContext> _factory;

    public GradePublishService(IDbContextFactory<ApplicationDbContext> factory) =>
        _factory = factory;

    public async Task PublishAsync(ClaimsPrincipal user, PublishGradesRequest request)
    {
        await using var context = await _factory.CreateDbContextAsync();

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

        var attemptIds = (request.AttemptIds ?? []).Distinct().ToList();
        var submissionIds = (request.SubmissionIds ?? []).Distinct().ToList();

        // Only graded work inside this teacher's workspace.
        var attempts = await context.QuizAttempts
            .Where(a => attemptIds.Contains(a.Id) &&
                        a.WorkspaceId == workspaceId &&
                        a.Status == AttemptStatus.Graded)
            .ToListAsync();

        var submissions = await context.HomeworkSubmissions
            .Where(s => submissionIds.Contains(s.Id) &&
                        s.WorkspaceId == workspaceId &&
                        s.Score != null)
            .ToListAsync();

        if (attempts.Count != attemptIds.Count || submissions.Count != submissionIds.Count)
        {
            throw new ValidationException("Some grades cannot be published.");
        }

        var now = DateTime.UtcNow;

        foreach (var attempt in attempts)
        {
            attempt.PublishedAtUtc ??= now;
        }

        foreach (var submission in submissions)
        {
            submission.PublishedAtUtc ??= now;
        }

        await context.SaveChangesAsync();
    }
}