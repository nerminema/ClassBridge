using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

public sealed class GradebookService
{
    private readonly IDbContextFactory<ApplicationDbContext> _factory;

    public GradebookService(IDbContextFactory<ApplicationDbContext> factory) =>
        _factory = factory;

    // With a group: only that group's students, and only work given to
    // the group or to every student in the workspace.
    public async Task<List<GradebookRow>> GetAsync(
        ClaimsPrincipal user,
        int? groupId = null)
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

        var attemptQuery = context.QuizAttempts
            .AsNoTracking()
            .Include(a => a.Quiz)
            .Include(a => a.Student)
            .Where(a => a.WorkspaceId == workspaceId &&
                        !a.Quiz.IsArchived &&
                        !a.Student.IsArchived &&
                        a.Status != AttemptStatus.InProgress);

        var homeworkQuery = context.HomeworkSubmissions
            .AsNoTracking()
            .Where(s => s.WorkspaceId == workspaceId &&
                        !s.Assignment.IsArchived &&
                        !s.Student.IsArchived);

        if (groupId is > 0)
        {
            var id = groupId.Value;

            var groupStudentIds = GroupAccess
                .StudentsInGroup(context, workspaceId, id)
                .Select(student => student.Id);

            attemptQuery = attemptQuery.Where(a =>
                (a.Quiz.GroupId == id || a.Quiz.GroupId == null) &&
                groupStudentIds.Contains(a.StudentId));

            homeworkQuery = homeworkQuery.Where(s =>
                (s.Assignment.GroupId == id || s.Assignment.GroupId == null) &&
                groupStudentIds.Contains(s.StudentId));
        }

        var attempts = await attemptQuery.ToListAsync();

        // One row per student and quiz. A waiting attempt shows as pending,
        // otherwise the best graded attempt counts (same rule as SCR-52).
        var quizRows = attempts
            .GroupBy(a => new { a.StudentId, a.QuizId })
            .Select(group =>
            {
                var attempt = group
                    .OrderByDescending(a => a.Status == AttemptStatus.AwaitingMarking)
                    .ThenByDescending(a => a.MaxScore > 0 ? (a.Score ?? 0) / a.MaxScore : 0)
                    .ThenBy(a => a.AttemptNumber)
                    .First();

                var graded = attempt.Status == AttemptStatus.Graded;

                return new GradebookRow
                {
                    StudentId = attempt.StudentId,
                    StudentCode = attempt.Student.StudentCode,
                    StudentName = attempt.Student.FullName,
                    Type = "Quiz",
                    RecordId = attempt.Id,
                    IsPublished = attempt.PublishedAtUtc != null,
                    AssessmentId = attempt.QuizId,
                    Title = attempt.Quiz.Title,
                    IsGraded = graded,
                    Score = graded ? attempt.Score : null,
                    MaxScore = attempt.MaxScore,
                    SubmittedAtUtc = attempt.SubmittedAtUtc ?? attempt.StartedAtUtc,
                    Link = $"attempts/{attempt.Id}/review"
                };
            });

        var homeworkRows = await homeworkQuery
            .Select(s => new GradebookRow
            {
                StudentId = s.StudentId,
                StudentCode = s.Student.StudentCode,
                StudentName = s.Student.FullName,
                Type = "Homework",
                RecordId = s.Id,
                IsPublished = s.PublishedAtUtc != null,
                AssessmentId = s.AssignmentId,
                Title = s.Assignment.Title,
                IsGraded = s.Score != null,
                Score = s.Score,
                MaxScore = s.Assignment.MaxScore,
                SubmittedAtUtc = s.SubmittedAtUtc,
                IsLate = s.SubmittedAtUtc > s.Assignment.DueAtUtc
            })
            .ToListAsync();

        foreach (var row in homeworkRows)
        {
            row.Link = $"assignments/{row.AssessmentId}/submissions/{row.StudentId}";
        }

        // Interactive ebooks that have an answer key. Always "published":
        // the student sees the marks in the ebook itself.
        var ebookQuery = context.EbookAttempts
            .AsNoTracking()
            .Where(a => a.WorkspaceId == workspaceId &&
                        a.MaxScore > 0 &&
                        a.Status != EbookAttemptStatus.InProgress &&
                        !a.Student.IsArchived);

        if (groupId is > 0)
        {
            var id = groupId.Value;

            var groupStudentIds = GroupAccess
                .StudentsInGroup(context, workspaceId, id)
                .Select(student => student.Id);

            ebookQuery = ebookQuery.Where(a =>
                (a.Ebook.Material.Lesson.GroupId == id ||
                 a.Ebook.Material.Lesson.GroupId == null) &&
                groupStudentIds.Contains(a.StudentId));
        }

        var ebookAttempts = await ebookQuery
            .Select(a => new
            {
                a.Id,
                a.EbookId,
                a.StudentId,
                a.Student.StudentCode,
                a.Student.FullName,
                Title = a.Ebook.Material.Title,
                a.Status,
                a.Score,
                a.MaxScore,
                a.AttemptNumber,
                Submitted = a.SubmittedAtUtc ?? a.StartedAtUtc
            })
            .ToListAsync();

        var ebookRows = ebookAttempts
            .GroupBy(a => new { a.StudentId, a.EbookId })
            .Select(group =>
            {
                var attempt = group
                    .OrderByDescending(a => a.Status == EbookAttemptStatus.AwaitingMarking)
                    .ThenByDescending(a => a.Score / a.MaxScore)
                    .ThenBy(a => a.AttemptNumber)
                    .First();

                var graded = attempt.Status == EbookAttemptStatus.Graded;

                return new GradebookRow
                {
                    StudentId = attempt.StudentId,
                    StudentCode = attempt.StudentCode,
                    StudentName = attempt.FullName,
                    Type = "Ebook",
                    RecordId = attempt.Id,
                    IsPublished = true,
                    AssessmentId = attempt.EbookId,
                    Title = attempt.Title,
                    IsGraded = graded,
                    Score = graded ? attempt.Score : null,
                    MaxScore = attempt.MaxScore,
                    SubmittedAtUtc = attempt.Submitted,
                    Link = $"/ebooks/attempts/{attempt.Id}/mark"
                };
            });

        return quizRows
            .Concat(homeworkRows)
            .Concat(ebookRows)
            .OrderBy(r => r.StudentName)
            .ThenByDescending(r => r.SubmittedAtUtc)
            .ToList();
    }
}