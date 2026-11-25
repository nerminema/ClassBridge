using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

public sealed class StudentService
{
    private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;

    public StudentService(
        IDbContextFactory<ApplicationDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    public async Task<StudentListResponse> GetStudentsAsync(
        ClaimsPrincipal user,
        string? search,
        int page = 1)
    {
        const int pageSize = 20;

        if (page < 1 || page > int.MaxValue / pageSize)
        {
            throw new ValidationException("Invalid page number.");
        }

        search = search?.Trim();

        if (search?.Length > 100)
        {
            throw new ValidationException(
                "Search text cannot exceed 100 characters.");
        }

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        var query = context.Students
            .AsNoTracking()
            .Where(student =>
                student.WorkspaceId == workspaceId &&
                !student.IsArchived);

        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(student =>
                student.FullName.Contains(search) ||
                student.StudentCode.Contains(search));
        }

        var totalCount = await query.CountAsync();

        var items = await query
            .OrderBy(student => student.FullName)
            .ThenBy(student => student.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(student => new StudentListItem
            {
                Id = student.Id,
                StudentCode = student.StudentCode,
                FullName = student.FullName,
                Email = student.Email,
                PhoneNumber = student.PhoneNumber,
                DateOfBirth = student.DateOfBirth
            })
            .ToListAsync();

        return new StudentListResponse
        {
            Items = items,
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize
        };
    }

    public async Task<StudentListItem> CreateStudentAsync(
        ClaimsPrincipal user,
        CreateStudentRequest request)
    {
        // Normalize before validating.
        var input = new CreateStudentRequest
        {
            StudentCode = (request.StudentCode ?? string.Empty)
                .Trim()
                .ToUpperInvariant(),

            FullName = (request.FullName ?? string.Empty).Trim(),

            Email = NormalizeOptional(request.Email),
            PhoneNumber = NormalizeOptional(request.PhoneNumber),
            DateOfBirth = request.DateOfBirth
        };

        Validator.ValidateObject(
            input,
            new ValidationContext(input),
            validateAllProperties: true);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        if (input.DateOfBirth is { } birthDate && birthDate > today)
        {
            throw new ValidationException(
                "Date of birth cannot be in the future.");
        }

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        var codeExists = await context.Students.AnyAsync(student =>
            student.WorkspaceId == workspaceId &&
            student.StudentCode == input.StudentCode);

        if (codeExists)
        {
            throw new ValidationException(
                "This student code is already used in your workspace.");
        }

        var student = new Student
        {
            WorkspaceId = workspaceId,
            StudentCode = input.StudentCode,
            FullName = input.FullName,
            Email = input.Email,
            PhoneNumber = input.PhoneNumber,
            DateOfBirth = input.DateOfBirth
        };

        context.Students.Add(student);

        try
        {
            await context.SaveChangesAsync();
        }
        catch (DbUpdateException exception)
            when (exception.InnerException is SqlException sqlException &&
                  (sqlException.Number == 2601 ||
                   sqlException.Number == 2627))
        {
            // The database also protects against concurrent duplicates.
            throw new ValidationException(
                "This student code is already used in your workspace.");
        }

        return new StudentListItem
        {
            Id = student.Id,
            StudentCode = student.StudentCode,
            FullName = student.FullName,
            Email = student.Email,
            PhoneNumber = student.PhoneNumber,
            DateOfBirth = student.DateOfBirth
        };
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

        // Initial version: use the teacher's first active owned workspace.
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

    private static string? NormalizeOptional(string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? null
            : value.Trim();
    }
}