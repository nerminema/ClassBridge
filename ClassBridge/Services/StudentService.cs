using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

public sealed class StudentService(IDbContextFactory<ApplicationDbContext> contextFactory)
{
    private const int PageSize = 10;

    public async Task<StudentListResponse> GetStudentsAsync(ClaimsPrincipal user,
        string? search, int page = 1, bool includeArchived = false, int? groupId = null)
    {
        if (page < 1 || page > int.MaxValue / PageSize)
            throw Error(400, "The page number is invalid.");
        search = search?.Trim();
        if (search?.Length > 100) throw Error(400, "Search must be 100 characters or fewer.");
        await using var db = await contextFactory.CreateDbContextAsync();
        int workspaceId = await GetWorkspaceIdAsync(db, user);
        var query = db.Students.AsNoTracking().Where(s => s.WorkspaceId == workspaceId);
        if (!includeArchived) query = query.Where(s => !s.IsArchived);
        // Group filter: profiles whose login is an active Student member of the group.
        if (groupId is > 0)
            query = query.Where(s => s.UserId != null && db.GroupMembers.Any(m =>
                m.GroupId == groupId && m.UserId == s.UserId &&
                m.Role == GroupRole.Student && m.Status == GroupMemberStatus.Active));
        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(s => s.FullName.Contains(search) || s.StudentCode.Contains(search));
        int count = await query.CountAsync();
        var records = await query.OrderBy(s => s.FullName).ThenBy(s => s.Id)
            .Skip((page - 1) * PageSize).Take(PageSize).ToListAsync();
        return new StudentListResponse
        {
            Items = records.Select(s => (StudentListItem)ToDetails(s)).ToList(),
            TotalCount = count, Page = page, PageSize = PageSize
        };
    }

    public async Task<StudentDetailsResponse> GetStudentAsync(ClaimsPrincipal user, int id)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        int workspaceId = await GetWorkspaceIdAsync(db, user);
        var details = await WithFlagsAsync(db, await FindAsync(db, workspaceId, id));
        details.ParentPhone = (await ParentLinkRequestService.ParentPhonesAsync(db, [id]))
            .GetValueOrDefault(id);
        return details;
    }

    // The profile flag stays until the teacher removes it. The flagged
    // attempts keep their record.
    public async Task<StudentDetailsResponse> RemoveFlagAsync(ClaimsPrincipal user, int id)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        int workspaceId = await GetWorkspaceIdAsync(db, user);
        var student = await FindAsync(db, workspaceId, id);
        int removed = await db.Students.Where(s => s.WorkspaceId == workspaceId &&
                s.Id == id && s.FlaggedAtUtc != null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(s => s.FlaggedAtUtc, (DateTime?)null));
        if (removed > 0)
        {
            WorkspaceAudit.Add(db, workspaceId, user, "student.unflag", "Student",
                id.ToString(CultureInfo.InvariantCulture), student.FullName, "Quiz flag removed");
            await db.SaveChangesAsync();
        }
        return ToDetails(await FindAsync(db, workspaceId, id));
    }

    // The attempts behind the standing flag, newest first.
    private static async Task<StudentDetailsResponse> WithFlagsAsync(
        ApplicationDbContext db, Student student)
    {
        var details = ToDetails(student);
        if (student.FlaggedAtUtc is not { } since) return details;
        details.Flags = await db.QuizAttempts.AsNoTracking()
            .Where(t => t.StudentId == student.Id && t.WorkspaceId == student.WorkspaceId &&
                        t.FlaggedAtUtc >= since)
            .OrderByDescending(t => t.FlaggedAtUtc)
            .Select(t => new StudentFlagItem
            {
                AttemptId = t.Id, QuizTitle = t.Quiz.Title,
                FlaggedAtUtc = t.FlaggedAtUtc!.Value,
                LeaveCount = t.LeaveCount, AwaySeconds = t.AwaySeconds
            }).ToListAsync();
        foreach (var flag in details.Flags) flag.FlaggedAtUtc = Utc(flag.FlaggedAtUtc);
        return details;
    }

    public async Task<StudentDetailsResponse> CreateStudentAsync(ClaimsPrincipal user,
        CreateStudentRequest request)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        int workspaceId = await GetWorkspaceIdAsync(db, user);
        NormalizeAndValidate(request);
        await CheckCodeAsync(db, workspaceId, request.StudentCode);
        var student = new Student
        {
            WorkspaceId = workspaceId, StudentCode = request.StudentCode,
            FullName = request.FullName, Email = request.Email,
            PhoneNumber = request.PhoneNumber, DateOfBirth = request.DateOfBirth,
            IsArchived = false, CreatedAtUtc = DateTime.UtcNow
        };
        db.Students.Add(student);
        await using var transaction = await db.Database.BeginTransactionAsync();
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException exception) when (IsDuplicate(exception))
        { throw DuplicateCode(); }
        WorkspaceAudit.Add(db, workspaceId, user, "student.create", "Student",
            student.Id.ToString(CultureInfo.InvariantCulture), student.FullName, "Code " + student.StudentCode);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return ToDetails(student);
    }

    public async Task<StudentDetailsResponse> UpdateStudentAsync(ClaimsPrincipal user,
        int id, UpdateStudentRequest request)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        int workspaceId = await GetWorkspaceIdAsync(db, user);
        var current = await FindAsync(db, workspaceId, id);
        if (current.IsArchived) throw Error(409, "Restore this student before editing the profile.");
        request.StudentCode = (request.StudentCode ?? string.Empty).Trim().ToUpperInvariant();
        Validate(request);
        await CheckCodeAsync(db, workspaceId, request.StudentCode, id);
        var expected = request.ExpectedUpdatedAtUtc;
        DateTime? next = NextVersion(current.UpdatedAtUtc);
        int affected;
        await using var transaction = await db.Database.BeginTransactionAsync();
        try
        {
            // The WHERE clause and UPDATE execute atomically. No schema change
            // is needed; UpdatedAtUtc is the existing optimistic version token.
            affected = await db.Students.Where(s => s.WorkspaceId == workspaceId &&
                    s.Id == id && !s.IsArchived && s.UpdatedAtUtc == expected)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(s => s.StudentCode, request.StudentCode)
                    .SetProperty(s => s.UpdatedAtUtc, next));
        }
        catch (Exception exception) when (IsDuplicate(exception)) { throw DuplicateCode(); }
        if (affected == 0) throw Conflict();
        WorkspaceAudit.Add(db, workspaceId, user, "student.update", "Student",
            id.ToString(CultureInfo.InvariantCulture), current.FullName,
            current.StudentCode == request.StudentCode
                ? "No field changed" : $"code {current.StudentCode} → {request.StudentCode}");
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return ToDetails(await FindAsync(db, workspaceId, id));
    }

    public async Task<StudentDetailsResponse> SetArchivedAsync(ClaimsPrincipal user,
        int id, bool archived, ChangeStudentStatusRequest request)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        int workspaceId = await GetWorkspaceIdAsync(db, user);
        var current = await FindAsync(db, workspaceId, id);
        if (current.IsArchived == archived)
            throw Error(409, archived ? "This student is already archived. Reload the record."
                : "This student is already active. Reload the record.");
        var expected = request.ExpectedUpdatedAtUtc;
        DateTime? next = NextVersion(current.UpdatedAtUtc);
        await using var transaction = await db.Database.BeginTransactionAsync();
        int affected = await db.Students.Where(s => s.WorkspaceId == workspaceId &&
                s.Id == id && s.IsArchived != archived && s.UpdatedAtUtc == expected)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(s => s.IsArchived, archived)
                .SetProperty(s => s.UpdatedAtUtc, next));
        if (affected == 0) throw Conflict();
        WorkspaceAudit.Add(db, workspaceId, user, archived ? "student.archive" : "student.restore",
            "Student", id.ToString(CultureInfo.InvariantCulture), current.FullName, "Code " + current.StudentCode);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return ToDetails(await FindAsync(db, workspaceId, id));
    }

    // SCR-17: the student's groups (past and present), every piece of
    // graded or submitted work, and their payments in this workspace.
    // Teachers see marks before they are published; IsPublished says
    // whether the student can see them too.
    public async Task<StudentHistoryResponse> GetHistoryAsync(ClaimsPrincipal user, int id)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        int workspaceId = await GetWorkspaceIdAsync(db, user);
        var student = await FindAsync(db, workspaceId, id);
        var history = new StudentHistoryResponse();

        if (student.UserId is { } userId)
        {
            history.Enrollments = await db.GroupMembers.AsNoTracking()
                .Where(m => m.UserId == userId && m.Role == GroupRole.Student &&
                            m.Group.WorkspaceId == workspaceId)
                .OrderBy(m => m.Status != GroupMemberStatus.Active)
                .ThenByDescending(m => m.JoinedAtUtc)
                .Select(m => new StudentEnrollmentItem
                {
                    GroupId = m.GroupId, GroupName = m.Group.Name,
                    SubjectName = m.Group.Subject != null ? m.Group.Subject.Name : null,
                    TermName = m.Group.Term != null ? m.Group.Term.Name : null,
                    GroupArchived = m.Group.IsArchived, Status = m.Status,
                    JoinedAtUtc = m.JoinedAtUtc, LeftAtUtc = m.LeftAtUtc, PaidUntilUtc = m.PaidUntilUtc
                }).ToListAsync();

            // An organization's teacher sees payments only when allowed to,
            // and not those made while another teacher had the group.
            var teacherId = user.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var money = db.GroupPayments.AsNoTracking()
                .Where(p => p.StudentUserId == userId && p.Group.WorkspaceId == workspaceId);

            if (await OrganizationAccess.MemberAsync(db, teacherId) is not null)
            {
                money = await OrganizationAccess.MaySeeOwnEarningsAsync(db, teacherId)
                    ? money.Where(p => p.TeacherUserId == null || p.TeacherUserId == teacherId)
                    : money.Where(p => false);
            }

            var payments = await money
                .OrderByDescending(p => p.CreatedAtUtc).Take(200)
                .Select(p => new
                {
                    p.CreatedAtUtc, p.PaidAtUtc, GroupName = p.Group.Name, p.Kind,
                    LessonTitle = p.Lesson != null ? p.Lesson.Title : null, p.AmountEgp, p.Status
                }).ToListAsync();

            history.Payments = payments.Select(p => new StudentPaymentItem
            {
                DateUtc = Utc(p.PaidAtUtc ?? p.CreatedAtUtc), GroupName = p.GroupName,
                Kind = p.Kind switch
                {
                    GroupPaymentKind.Join => "Join",
                    GroupPaymentKind.Renewal => "Renewal",
                    _ => "Lesson: " + (p.LessonTitle ?? "removed lesson")
                },
                AmountEgp = p.AmountEgp, Status = p.Status.ToString()
            }).ToList();

            foreach (var e in history.Enrollments)
            {
                e.JoinedAtUtc = Utc(e.JoinedAtUtc);
                e.LeftAtUtc = e.LeftAtUtc is { } left ? Utc(left) : null;
                e.PaidUntilUtc = e.PaidUntilUtc is { } paid ? Utc(paid) : null;
            }
        }

        var homework = await db.HomeworkSubmissions.AsNoTracking()
            .Where(s => s.StudentId == id && s.WorkspaceId == workspaceId)
            .Select(s => new
            {
                s.AssignmentId, s.Assignment.Title, GroupName = s.Assignment.Group != null ? s.Assignment.Group.Name : null,
                s.SubmittedAtUtc, s.Assignment.DueAtUtc, s.Score, s.Assignment.MaxScore, s.PublishedAtUtc
            }).ToListAsync();

        var attempts = await db.QuizAttempts.AsNoTracking()
            .Where(t => t.StudentId == id && t.WorkspaceId == workspaceId &&
                        t.Status != AttemptStatus.InProgress)
            .Select(t => new
            {
                t.QuizId, t.Quiz.Title, GroupName = t.Quiz.Group != null ? t.Quiz.Group.Name : null,
                t.AttemptNumber, t.StartedAtUtc, t.SubmittedAtUtc, t.Score, t.MaxScore, t.PassingPercent, t.PublishedAtUtc
            }).ToListAsync();

        history.Grades = homework.Select(h => new StudentHistoryGrade
            {
                Type = "Homework", ItemId = h.AssignmentId, Title = h.Title,
                GroupName = h.GroupName ?? "All groups", DateUtc = Utc(h.SubmittedAtUtc),
                Score = h.Score, MaxScore = h.MaxScore,
                Percent = h.Score is { } score ? Percent(score, h.MaxScore) : null,
                IsPublished = h.PublishedAtUtc != null, WasLate = h.SubmittedAtUtc > h.DueAtUtc
            })
            .Concat(attempts.Select(t => new StudentHistoryGrade
            {
                Type = "Quiz", ItemId = t.QuizId,
                Title = t.AttemptNumber > 1 ? $"{t.Title} (attempt {t.AttemptNumber})" : t.Title,
                GroupName = t.GroupName ?? "All groups", DateUtc = Utc(t.SubmittedAtUtc ?? t.StartedAtUtc),
                Score = t.Score, MaxScore = t.MaxScore,
                Percent = t.Score is { } score ? Percent(score, t.MaxScore) : null,
                IsPublished = t.PublishedAtUtc != null,
                Passed = t.Score is { } s && t.MaxScore > 0 ? Percent(s, t.MaxScore) >= t.PassingPercent : null
            }))
            .OrderByDescending(g => g.DateUtc)
            .ToList();

        static decimal? Average(IEnumerable<StudentHistoryGrade> grades)
        {
            var marked = grades.Where(g => g.Percent is not null).ToList();
            return marked.Count == 0 ? null : Math.Round(marked.Average(g => g.Percent!.Value), 1);
        }

        history.HomeworkAveragePercent = Average(history.Grades.Where(g => g.Type == "Homework"));
        history.QuizAveragePercent = Average(history.Grades.Where(g => g.Type == "Quiz"));
        return history;
    }

    private static decimal Percent(decimal score, decimal max) =>
        max <= 0 ? 0 : Math.Round(score / max * 100, 1);

    private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static async Task<int> GetWorkspaceIdAsync(ApplicationDbContext db, ClaimsPrincipal user)
    {
        string? userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (user.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(userId))
            throw Error(401, "Your session has expired. Please sign in again.");
        if (!user.IsInRole(AppRoles.Teacher)) throw Error(403, "Only teachers can manage students.");
        int? id = await db.Workspaces.AsNoTracking()
            .Where(w => w.IsActive && w.OwnerUserId == userId &&
                w.Members.Any(m => m.UserId == userId && m.IsActive))
            .OrderBy(w => w.Id).Select(w => (int?)w.Id).FirstOrDefaultAsync();
        return id ?? throw Error(403, "An active teacher workspace is required.");
    }

    private static async Task<Student> FindAsync(ApplicationDbContext db, int workspaceId, int id) =>
        await db.Students.AsNoTracking().SingleOrDefaultAsync(s =>
            s.WorkspaceId == workspaceId && s.Id == id)
        ?? throw Error(404, "The student could not be found in your workspace.");

    private static async Task CheckCodeAsync(ApplicationDbContext db, int workspaceId,
        string code, int? excludeId = null)
    {
        // Archived codes remain reserved to preserve identity and history.
        if (await db.Students.AnyAsync(s => s.WorkspaceId == workspaceId &&
            s.StudentCode == code && (!excludeId.HasValue || s.Id != excludeId.Value)))
            throw DuplicateCode();
    }

    private static void NormalizeAndValidate(CreateStudentRequest request)
    {
        request.StudentCode = (request.StudentCode ?? string.Empty).Trim().ToUpperInvariant();
        request.FullName = (request.FullName ?? string.Empty).Trim();
        request.Email = EmptyToNull(request.Email);
        request.PhoneNumber = EmptyToNull(request.PhoneNumber);
        Validate(request);
        if (request.DateOfBirth > DateOnly.FromDateTime(DateTime.UtcNow))
            throw Error(400, "Date of birth cannot be in the future.");
    }

    private static void Validate(object request)
    {
        var results = new List<ValidationResult>();
        if (!Validator.TryValidateObject(request, new ValidationContext(request), results, true))
            throw Error(400, string.Join(" ", results.Select(r => r.ErrorMessage)));
    }

    private static string? EmptyToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static DateTime NextVersion(DateTime? previous)
    {
        DateTime next = DateTime.UtcNow;
        return previous.HasValue && next <= previous.Value ? previous.Value.AddTicks(1) : next;
    }

    private static StudentDetailsResponse ToDetails(Student s) => new()
    {
        Id = s.Id, StudentCode = s.StudentCode, FullName = s.FullName,
        Email = s.Email, PhoneNumber = s.PhoneNumber, DateOfBirth = s.DateOfBirth,
        IsArchived = s.IsArchived, HasLoginAccount = !string.IsNullOrWhiteSpace(s.UserId), UserId = s.UserId,
        Flagged = s.FlaggedAtUtc is not null,
        CreatedAtUtc = DateTime.SpecifyKind(s.CreatedAtUtc, DateTimeKind.Utc),
        UpdatedAtUtc = s.UpdatedAtUtc.HasValue
            ? DateTime.SpecifyKind(s.UpdatedAtUtc.Value, DateTimeKind.Utc) : null
    };

    private static bool IsDuplicate(Exception exception) =>
        exception is SqlException { Number: 2601 or 2627 } ||
        exception.InnerException is SqlException { Number: 2601 or 2627 };

    private static StudentOperationException Error(int status, string message) => new(status, message);
    private static StudentOperationException DuplicateCode() => Error(400,
        "This student code is already used in your workspace, including archived students.");
    private static StudentOperationException Conflict() => Error(409,
        "This student changed after you opened it. Reload the latest record before saving.");
}
