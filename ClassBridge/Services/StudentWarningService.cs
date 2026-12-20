using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// A teacher's written warning to a student. The student and their confirmed
// parent both get a notification; the action is kept in the workspace audit.
public sealed class StudentWarningService(
    IDbContextFactory<ApplicationDbContext> contextFactory,
    NotificationService notifications,
    AuthenticationStateProvider authentication) : IStudentWarningGateway
{
    public async Task<string> WarnAsync(int studentId, string reason)
    {
        var user = (await authentication.GetAuthenticationStateAsync()).User;
        return await WarnAsync(user, studentId, reason);
    }

    public async Task<string> WarnAsync(ClaimsPrincipal user, int studentId, string reason)
    {
        var teacherId = user.FindFirstValue(ClaimTypes.NameIdentifier);

        if (user.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(teacherId) ||
            !user.IsInRole(AppRoles.Teacher))
        {
            throw new UnauthorizedAccessException("Only teachers can warn students.");
        }

        reason = (reason ?? string.Empty).Trim();

        if (reason.Length is < 3 or > 500)
        {
            throw new ValidationException("Write the reason, between 3 and 500 characters.");
        }

        await using var db = await contextFactory.CreateDbContextAsync();

        var workspaceId = await db.Workspaces
            .AsNoTracking()
            .Where(w => w.IsActive && w.OwnerUserId == teacherId)
            .OrderBy(w => w.Id)
            .Select(w => (int?)w.Id)
            .FirstOrDefaultAsync()
            ?? throw new UnauthorizedAccessException("An active teacher workspace is required.");

        var student = await db.Students
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == studentId && s.WorkspaceId == workspaceId && !s.IsArchived)
            ?? throw new ValidationException("The student could not be found.");

        if (string.IsNullOrWhiteSpace(student.UserId))
        {
            throw new ValidationException(
                $"{student.FullName} has no login account yet, so there is nobody to send the warning to.");
        }

        var parentId = await db.Users
            .AsNoTracking()
            .Where(u => u.Id == student.UserId &&
                        u.ParentUserId != null &&
                        u.ParentLinkStatus == ParentLinks.Confirmed)
            .Select(u => u.ParentUserId)
            .FirstOrDefaultAsync();

        var teacherName = await db.Users
            .AsNoTracking()
            .Where(u => u.Id == teacherId)
            .Select(u => u.FullName)
            .FirstOrDefaultAsync();

        var from = string.IsNullOrWhiteSpace(teacherName) ? "your teacher" : teacherName.Trim();

        await notifications.CreateAsync(
            workspaceId, student.UserId, NotificationType.StudentAlert,
            "Warning from your teacher",
            $"{from}: {reason}",
            null);

        if (!string.IsNullOrWhiteSpace(parentId))
        {
            await notifications.CreateAsync(
                workspaceId, parentId, NotificationType.StudentAlert,
                $"Warning for {student.FullName}",
                $"{from} gave {student.FullName} a warning: {reason}",
                null);
        }

        WorkspaceAudit.Add(db, workspaceId, user, "student.warn", "Student",
            student.Id.ToString(CultureInfo.InvariantCulture), student.FullName, reason);
        await db.SaveChangesAsync();

        return parentId is null
            ? $"Warning sent to {student.FullName}."
            : $"Warning sent to {student.FullName} and their parent.";
    }
}
