using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

public sealed class SessionService
{
    private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;

    public SessionService(
        IDbContextFactory<ApplicationDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    public async Task<List<SessionItem>> GetSessionsAsync(
        ClaimsPrincipal user,
        DateTime fromUtc,
        DateTime toUtc,
        int? groupId)
    {
        fromUtc = ToUtc(fromUtc);
        toUtc = ToUtc(toUtc);

        if (toUtc <= fromUtc)
        {
            throw new ValidationException(
                "The end date must be after the start date.");
        }

        if ((toUtc - fromUtc).TotalDays > 62)
        {
            throw new ValidationException(
                "The date range cannot exceed 62 days.");
        }

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        // Reading is open to assistants too, for their own groups only.
        var scope = await StaffAccess.ResolveAsync(context, user);
        var workspaceId = scope.WorkspaceId;
        var all = scope.IsOwner;
        var groups = scope.GroupIds;

        var query = context.ClassSessions
            .AsNoTracking()
            .Include(session => session.Group)
            .Where(session =>
                session.WorkspaceId == workspaceId &&
                session.AttendanceForLessonId == null &&
                session.StartsAtUtc >= fromUtc &&
                session.StartsAtUtc < toUtc &&
                (all || groups.Contains(session.GroupId ?? 0)));

        if (groupId is > 0)
        {
            var id = groupId.Value;
            query = query.Where(session => session.GroupId == id);
        }

        var sessions = await query
            .OrderBy(session => session.StartsAtUtc)
            .ThenBy(session => session.Id)
            .ToListAsync();

        return sessions.Select(ToItem).ToList();
    }

    public async Task<SessionItem?> GetSessionAsync(
        ClaimsPrincipal user,
        int id)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        var session = await context.ClassSessions
            .AsNoTracking()
            .Include(item => item.Group)
            .FirstOrDefaultAsync(item =>
                item.Id == id &&
                item.WorkspaceId == workspaceId);

        return session is null ? null : ToItem(session);
    }

    public async Task<SessionItem> CreateSessionAsync(
        ClaimsPrincipal user,
        SaveSessionRequest request)
    {
        var input = Normalize(request);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        await GroupAccess.EnsureGroupAsync(context, workspaceId, input.GroupId);
        await EnsureNoOverlapAsync(context, workspaceId, input, exceptId: null);

        var session = new ClassSession
        {
            WorkspaceId = workspaceId,
            GroupId = input.GroupId,
            Title = input.Title,
            StartsAtUtc = input.StartsAtUtc,
            EndsAtUtc = input.EndsAtUtc,
            Location = input.Location,
            Notes = input.Notes,
            Status = SessionStatus.Scheduled
        };

        context.ClassSessions.Add(session);
        await context.SaveChangesAsync();

        return ToItem(session);
    }

    // Returns null when the session is not found in the workspace.
    public async Task<SessionItem?> UpdateSessionAsync(
        ClaimsPrincipal user,
        int id,
        SaveSessionRequest request)
    {
        var input = Normalize(request);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        var session = await context.ClassSessions
            .FirstOrDefaultAsync(item =>
                item.Id == id &&
                item.WorkspaceId == workspaceId);

        if (session is null)
        {
            return null;
        }

        if (session.Status == SessionStatus.Cancelled)
        {
            throw new ValidationException(
                "A cancelled session cannot be edited.");
        }

        // An unchanged group may stay even if it was archived since.
        if (session.GroupId != input.GroupId)
        {
            await GroupAccess.EnsureGroupAsync(
                context,
                workspaceId,
                input.GroupId);
        }

        await EnsureNoOverlapAsync(context, workspaceId, input, exceptId: session.Id);

        session.GroupId = input.GroupId;
        session.Title = input.Title;
        session.StartsAtUtc = input.StartsAtUtc;
        session.EndsAtUtc = input.EndsAtUtc;
        session.Location = input.Location;
        session.Notes = input.Notes;
        session.UpdatedAtUtc = DateTime.UtcNow;

        await context.SaveChangesAsync();

        return ToItem(session);
    }

    // Returns null when the session is not found in the workspace.
    public async Task<SessionItem?> CancelSessionAsync(
        ClaimsPrincipal user,
        int id,
        CancelSessionRequest request)
    {
        var input = new CancelSessionRequest
        {
            Reason = (request.Reason ?? string.Empty).Trim()
        };

        Validator.ValidateObject(
            input,
            new ValidationContext(input),
            validateAllProperties: true);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetWorkspaceIdAsync(context, user);

        var session = await context.ClassSessions
            .FirstOrDefaultAsync(item =>
                item.Id == id &&
                item.WorkspaceId == workspaceId);

        if (session is null)
        {
            return null;
        }

        if (session.Status == SessionStatus.Cancelled)
        {
            throw new ValidationException(
                "This session is already cancelled.");
        }

        session.Status = SessionStatus.Cancelled;
        session.CancellationReason = input.Reason;
        session.UpdatedAtUtc = DateTime.UtcNow;

        await context.SaveChangesAsync();

        return ToItem(session);
    }

    // A group cannot have two sessions running at the same time. Back-to-back
    // sessions (one ends at 12:00, the next starts at 12:00) are fine, and
    // cancelled sessions free their slot.
    private static async Task EnsureNoOverlapAsync(
        ApplicationDbContext context,
        int workspaceId,
        SaveSessionRequest input,
        int? exceptId)
    {
        var clash = await context.ClassSessions
            .AsNoTracking()
            .Where(other =>
                other.WorkspaceId == workspaceId &&
                other.AttendanceForLessonId == null &&
                other.GroupId == input.GroupId &&
                other.Status != SessionStatus.Cancelled &&
                (exceptId == null || other.Id != exceptId) &&
                other.StartsAtUtc < input.EndsAtUtc &&
                other.EndsAtUtc > input.StartsAtUtc)
            .OrderBy(other => other.StartsAtUtc)
            .Select(other => new { other.Title, other.StartsAtUtc, other.EndsAtUtc, other.Workspace.TimeZoneId })
            .FirstOrDefaultAsync();

        if (clash is null)
        {
            return;
        }

        var start = Client.Services.WorkspaceTime.ToLocal(clash.StartsAtUtc, clash.TimeZoneId);
        var end = Client.Services.WorkspaceTime.ToLocal(clash.EndsAtUtc, clash.TimeZoneId);
        var culture = System.Globalization.CultureInfo.InvariantCulture;

        throw new ValidationException(
            $"This group already has \"{clash.Title}\" on " +
            $"{start.ToString("ddd d MMM", culture)} from " +
            $"{start.ToString("HH:mm", culture)} to {end.ToString("HH:mm", culture)}. " +
            "Pick a time that does not overlap it.");
    }

    private static SaveSessionRequest Normalize(SaveSessionRequest request)
    {
        var input = new SaveSessionRequest
        {
            GroupId = request.GroupId,
            Title = (request.Title ?? string.Empty).Trim(),
            StartsAtUtc = ToUtc(request.StartsAtUtc),
            EndsAtUtc = ToUtc(request.EndsAtUtc),
            Location = NormalizeOptional(request.Location),
            Notes = NormalizeOptional(request.Notes)
        };

        Validator.ValidateObject(
            input,
            new ValidationContext(input),
            validateAllProperties: true);

        return input;
    }

    private static SessionItem ToItem(ClassSession session)
    {
        return new SessionItem
        {
            Id = session.Id,
            GroupId = session.GroupId,
            GroupName = session.Group?.Name,
            Title = session.Title,
            StartsAtUtc = session.StartsAtUtc,
            EndsAtUtc = session.EndsAtUtc,
            Location = session.Location,
            Notes = session.Notes,
            IsCancelled = session.Status == SessionStatus.Cancelled,
            CancellationReason = session.CancellationReason
        };
    }

    private static DateTime ToUtc(DateTime value)
    {
        return value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };
    }

    private static string? NormalizeOptional(string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? null
            : value.Trim();
    }

    // Same rule as StudentService: only the teacher who owns the
    // workspace. Replace with a shared helper once Sherif defines
    // memberships for assistants.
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