using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

public sealed class StudentService(IDbContextFactory<ApplicationDbContext> contextFactory)
{
    private const int PageSize = 20;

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
        return ToDetails(await FindAsync(db, workspaceId, id));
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
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException exception) when (IsDuplicate(exception))
        { throw DuplicateCode(); }
        return ToDetails(student);
    }

    public async Task<StudentDetailsResponse> UpdateStudentAsync(ClaimsPrincipal user,
        int id, UpdateStudentRequest request)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        int workspaceId = await GetWorkspaceIdAsync(db, user);
        var current = await FindAsync(db, workspaceId, id);
        if (current.IsArchived) throw Error(409, "Restore this student before editing the profile.");
        NormalizeAndValidate(request);
        await CheckCodeAsync(db, workspaceId, request.StudentCode, id);
        var expected = request.ExpectedUpdatedAtUtc;
        DateTime? next = NextVersion(current.UpdatedAtUtc);
        int affected;
        try
        {
            // The WHERE clause and UPDATE execute atomically. No schema change
            // is needed; UpdatedAtUtc is the existing optimistic version token.
            affected = await db.Students.Where(s => s.WorkspaceId == workspaceId &&
                    s.Id == id && !s.IsArchived && s.UpdatedAtUtc == expected)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(s => s.StudentCode, request.StudentCode)
                    .SetProperty(s => s.FullName, request.FullName)
                    .SetProperty(s => s.Email, request.Email)
                    .SetProperty(s => s.PhoneNumber, request.PhoneNumber)
                    .SetProperty(s => s.DateOfBirth, request.DateOfBirth)
                    .SetProperty(s => s.UpdatedAtUtc, next));
        }
        catch (Exception exception) when (IsDuplicate(exception)) { throw DuplicateCode(); }
        if (affected == 0) throw Conflict();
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
        int affected = await db.Students.Where(s => s.WorkspaceId == workspaceId &&
                s.Id == id && s.IsArchived != archived && s.UpdatedAtUtc == expected)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(s => s.IsArchived, archived)
                .SetProperty(s => s.UpdatedAtUtc, next));
        if (affected == 0) throw Conflict();
        return ToDetails(await FindAsync(db, workspaceId, id));
    }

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
        var results = new List<ValidationResult>();
        if (!Validator.TryValidateObject(request, new ValidationContext(request), results, true))
            throw Error(400, string.Join(" ", results.Select(r => r.ErrorMessage)));
        if (request.DateOfBirth > DateOnly.FromDateTime(DateTime.UtcNow))
            throw Error(400, "Date of birth cannot be in the future.");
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
        IsArchived = s.IsArchived, HasLoginAccount = !string.IsNullOrWhiteSpace(s.UserId),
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
