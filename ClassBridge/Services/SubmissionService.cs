using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

public sealed class SubmissionService
{
    private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;
    private readonly HomeworkFileStorage _files;

    public SubmissionService(
        IDbContextFactory<ApplicationDbContext> contextFactory,
        HomeworkFileStorage files)
    {
        _contextFactory = contextFactory;
        _files = files;
    }

    // The teacher opens a file a student attached. Null when it is not in
    // this assignment of the teacher's workspace, or the file is gone.
    public async Task<MaterialDownload?> OpenFileAsync(
        ClaimsPrincipal user,
        int assignmentId,
        int fileId)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user, assignmentId);

        var file = await context.HomeworkSubmissionFiles
            .AsNoTracking()
            .Where(item =>
                item.Id == fileId &&
                item.WorkspaceId == workspaceId &&
                item.Submission.AssignmentId == assignmentId)
            .Select(item => new
            {
                item.StoredFileName,
                item.FileName,
                item.ContentType
            })
            .FirstOrDefaultAsync();

        if (file is null)
        {
            return null;
        }

        var stream = _files.Open(workspaceId, file.StoredFileName);

        return stream is null
            ? null
            : new MaterialDownload(stream, file.FileName, file.ContentType);
    }

    public async Task<AssignmentSubmissionsResponse?> GetSubmissionsAsync(
        ClaimsPrincipal user,
        int assignmentId)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user, assignmentId);

        var assignment = await context.Assignments
            .AsNoTracking()
            .FirstOrDefaultAsync(item =>
                item.Id == assignmentId &&
                item.WorkspaceId == workspaceId &&
                !item.IsArchived);

        if (assignment is null)
        {
            return null;
        }

        // Homework for a group is expected from the group's students;
        // homework without a group from every student in the workspace.
        var students = await GroupAccess
            .ExpectedStudents(context, workspaceId, assignment.GroupId)
            .AsNoTracking()
            .OrderBy(student => student.FullName)
            .Select(student => new
            {
                student.Id,
                student.StudentCode,
                student.FullName
            })
            .ToListAsync();

        var submissions = await context.HomeworkSubmissions
            .AsNoTracking()
            .Where(submission =>
                submission.AssignmentId == assignmentId &&
                submission.WorkspaceId == workspaceId)
            .Select(submission => new
            {
                submission.StudentId,
                submission.SubmittedAtUtc,
                submission.Score
            })
            .ToDictionaryAsync(submission => submission.StudentId);

        var items = students
            .Select(student =>
            {
                submissions.TryGetValue(student.Id, out var submission);

                DateTime? submittedAt = submission?.SubmittedAtUtc;

                return new SubmissionListItem
                {
                    StudentId = student.Id,
                    StudentCode = student.StudentCode,
                    StudentName = student.FullName,
                    Status = GetStatus(assignment.DueAtUtc, submittedAt),
                    SubmittedAtUtc = submittedAt,
                    Score = submission?.Score
                };
            })
            .ToList();

        return new AssignmentSubmissionsResponse
        {
            AssignmentId = assignment.Id,
            AssignmentTitle = assignment.Title,
            DueAtUtc = assignment.DueAtUtc,
            MaxScore = assignment.MaxScore,
            SubmittedCount =
                items.Count(item => item.Status == SubmissionStatus.Submitted),
            LateCount =
                items.Count(item => item.Status == SubmissionStatus.Late),
            MissingCount =
                items.Count(item => item.Status == SubmissionStatus.Missing),
            PendingCount =
                items.Count(item => item.Status == SubmissionStatus.Pending),
            Items = items
        };
    }

    public async Task<SubmissionDetails?> GetSubmissionAsync(
        ClaimsPrincipal user,
        int assignmentId,
        int studentId)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user, assignmentId);

        var assignment = await context.Assignments
            .AsNoTracking()
            .FirstOrDefaultAsync(item =>
                item.Id == assignmentId &&
                item.WorkspaceId == workspaceId &&
                !item.IsArchived);

        var student = await context.Students
            .AsNoTracking()
            .FirstOrDefaultAsync(item =>
                item.Id == studentId &&
                item.WorkspaceId == workspaceId &&
                !item.IsArchived);

        if (assignment is null || student is null)
        {
            return null;
        }

        var submission = await context.HomeworkSubmissions
            .AsNoTracking()
            .Include(item => item.Files)
            .FirstOrDefaultAsync(item =>
                item.AssignmentId == assignmentId &&
                item.StudentId == studentId &&
                item.WorkspaceId == workspaceId);

        return await WithEbookAttemptAsync(
            context, ToDetails(assignment, student, submission));
    }

    public async Task<SubmissionDetails?> GradeSubmissionAsync(
        ClaimsPrincipal user,
        int assignmentId,
        int studentId,
        GradeSubmissionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user, assignmentId);

        Validator.ValidateObject(
            request,
            new ValidationContext(request),
            validateAllProperties: true);

        var assignment = await context.Assignments
            .FirstOrDefaultAsync(item =>
                item.Id == assignmentId &&
                item.WorkspaceId == workspaceId &&
                !item.IsArchived);

        var student = await context.Students
            .FirstOrDefaultAsync(item =>
                item.Id == studentId &&
                item.WorkspaceId == workspaceId &&
                !item.IsArchived);

        if (assignment is null || student is null)
        {
            return null;
        }

        var submission = await context.HomeworkSubmissions
            .Include(item => item.Files)
            .FirstOrDefaultAsync(item =>
                item.AssignmentId == assignmentId &&
                item.StudentId == studentId &&
                item.WorkspaceId == workspaceId);

        if (submission is null)
        {
            throw new ValidationException(
                "This student has not submitted this homework yet.");
        }

        if (request.Score is { } score && score > assignment.MaxScore)
        {
            throw new ValidationException(
                $"Score cannot exceed the maximum score " +
                $"({assignment.MaxScore:0.##}).");
        }

        if (submission.PublishedAtUtc != null && submission.Score != request.Score)
        {
            throw new ValidationException(
                "This grade is published. Change it from Grade revisions.");
        }

        submission.GoogleResponseKey = null; // Manual edits take ownership.
        submission.Score = request.Score;
        submission.TeacherFeedback =
            string.IsNullOrWhiteSpace(request.Feedback)
                ? null
                : request.Feedback.Trim();
        submission.GradedAtUtc =
            request.Score.HasValue ? DateTime.UtcNow : null;
        submission.UpdatedAtUtc = DateTime.UtcNow;

        // Publishing stays with the teacher; an assistant's mark waits.
        if (request.Publish && request.Score.HasValue && user.IsInRole(AppRoles.Teacher))
        {
            submission.PublishedAtUtc ??= DateTime.UtcNow;
        }

        await context.SaveChangesAsync();

        return await WithEbookAttemptAsync(
            context, ToDetails(assignment, student, submission));
    }

    private static async Task<SubmissionDetails> WithEbookAttemptAsync(
        ApplicationDbContext context,
        SubmissionDetails details)
    {
        details.EbookAttemptId = await context.EbookAttempts
            .Where(attempt => attempt.AssignmentId == details.AssignmentId &&
                              attempt.StudentId == details.StudentId &&
                              attempt.SubmittedAtUtc != null)
            .OrderByDescending(attempt => attempt.AttemptNumber)
            .Select(attempt => (int?)attempt.Id)
            .FirstOrDefaultAsync();
        return details;
    }

    private static SubmissionStatus GetStatus(
        DateTime dueAtUtc,
        DateTime? submittedAtUtc)
    {
        if (submittedAtUtc is { } submitted)
        {
            return submitted > dueAtUtc
                ? SubmissionStatus.Late
                : SubmissionStatus.Submitted;
        }

        return DateTime.UtcNow > dueAtUtc
            ? SubmissionStatus.Missing
            : SubmissionStatus.Pending;
    }

    private static SubmissionDetails ToDetails(
        Assignment assignment,
        Student student,
        HomeworkSubmission? submission)
    {
        return new SubmissionDetails
        {
            AssignmentId = assignment.Id,
            AssignmentTitle = assignment.Title,
            DueAtUtc = assignment.DueAtUtc,
            MaxScore = assignment.MaxScore,
            AllowLateSubmissions = assignment.AllowLateSubmissions,
            LatePenaltyPercent = assignment.LatePenaltyPercent,
            StudentId = student.Id,
            StudentCode = student.StudentCode,
            StudentName = student.FullName,
            Status = GetStatus(
                assignment.DueAtUtc,
                submission?.SubmittedAtUtc),
            SubmittedAtUtc = submission?.SubmittedAtUtc,
            ResponseText = submission?.ResponseText ?? string.Empty,
            Files = (submission?.Files ?? [])
                .OrderBy(file => file.Id)
                .Select(file => new HomeworkFileInfo
                {
                    Id = file.Id,
                    FileName = file.FileName,
                    ContentType = file.ContentType,
                    SizeBytes = file.SizeBytes
                })
                .ToList(),
            Score = submission?.Score,
            TeacherFeedback = submission?.TeacherFeedback,
            GradedAtUtc = submission?.GradedAtUtc,
            PublishedAtUtc = submission?.PublishedAtUtc
        };
    }

    // The teacher, or an assistant of the assignment's group.
    private static async Task<int> GetWorkspaceIdAsync(
        ApplicationDbContext context,
        ClaimsPrincipal user,
        int assignmentId) =>
        (await StaffAccess.ForAssignmentAsync(context, user, assignmentId)).WorkspaceId;
}