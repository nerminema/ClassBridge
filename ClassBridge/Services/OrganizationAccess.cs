using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// What an organization's manager may be allowed to do. The owner may do
// everything.
public enum OrganizationPermission
{
    // Any active owner or manager: the dashboard and lists, without money.
    View,
    People,
    Groups,
    Money,
    Announcements,

    // Managers, settings and withdrawals.
    Owner
}

// The signed-in owner or manager and their organization.
public sealed record OrganizationScope(
    string UserId,
    int OrganizationId,
    string OrganizationName,
    string TimeZoneId,
    string OwnerUserId,
    bool IsOwner,
    bool CanManagePeople,
    bool CanManageGroups,
    bool CanManageMoney,
    bool CanSendAnnouncements)
{
    public bool Allows(OrganizationPermission permission) => IsOwner || permission switch
    {
        OrganizationPermission.View => true,
        OrganizationPermission.People => CanManagePeople,
        OrganizationPermission.Groups => CanManageGroups,
        OrganizationPermission.Money => CanManageMoney,
        OrganizationPermission.Announcements => CanSendAnnouncements,
        _ => false
    };
}

// One of an organization's teachers and the workspace that is theirs.
public sealed record OrganizationTeacher(
    string UserId,
    int WorkspaceId,
    string FullName,
    string? Email,
    bool IsActive,
    bool MaySeeEarnings);

// The rules of organization accounts. Everything is read from the database
// on each call, so a removed permission works at once.
public static class OrganizationAccess
{
    public static async Task<OrganizationScope> ResolveAsync(
        ApplicationDbContext context,
        ClaimsPrincipal user,
        OrganizationPermission permission = OrganizationPermission.View)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);

        if (user.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(userId))
        {
            throw Error(401, "Your session has expired. Please sign in again.");
        }

        var row = await context.OrganizationMembers
            .AsNoTracking()
            .Where(member => member.UserId == userId && member.IsActive &&
                             (member.Kind == OrganizationMemberKind.Owner ||
                              member.Kind == OrganizationMemberKind.Manager))
            .Select(member => new
            {
                member.Kind,
                member.OrganizationId,
                member.CanManagePeople,
                member.CanManageGroups,
                member.CanManageMoney,
                member.CanSendAnnouncements,
                member.Organization.Name,
                member.Organization.TimeZoneId,
                member.Organization.OwnerUserId,
                member.Organization.IsActive
            })
            .FirstOrDefaultAsync();

        // The sign-in role must agree with the row, so an account that was
        // changed elsewhere keeps no access.
        if (row is null || !user.IsInRole(row.Kind == OrganizationMemberKind.Owner
                ? AppRoles.Organization
                : AppRoles.OrganizationManager))
        {
            throw Error(403, "Only an organization's owner or managers can do this.");
        }

        if (!row.IsActive)
        {
            throw Error(403, "This organization is switched off. Contact ClassBridge.");
        }

        var scope = new OrganizationScope(userId, row.OrganizationId, row.Name, row.TimeZoneId,
            row.OwnerUserId, row.Kind == OrganizationMemberKind.Owner, row.CanManagePeople,
            row.CanManageGroups, row.CanManageMoney, row.CanSendAnnouncements);

        if (!scope.Allows(permission))
        {
            throw Error(403, "You don't have permission to do this. Ask the organization's owner.");
        }

        return scope;
    }

    // The account's place in an organization, or null for everyone else.
    public static Task<OrganizationMember?> MemberAsync(ApplicationDbContext context, string userId) =>
        context.OrganizationMembers
            .AsNoTracking()
            .FirstOrDefaultAsync(member => member.UserId == userId);

    // Money earned in a teacher's name: an independent teacher sees their
    // own; an organization's teacher only when the organization allows it.
    public static async Task<bool> MaySeeOwnEarningsAsync(ApplicationDbContext context, string userId)
    {
        var member = await MemberAsync(context, userId);
        return member is null ||
               (member.Kind == OrganizationMemberKind.Teacher && member.MaySeeEarnings);
    }

    // The organization's teachers, with their workspaces.
    public static async Task<List<OrganizationTeacher>> TeachersAsync(
        ApplicationDbContext context, int organizationId, string? onlyUserId = null)
    {
        var rows = await (
            from member in context.OrganizationMembers.AsNoTracking()
            where member.OrganizationId == organizationId &&
                  member.Kind == OrganizationMemberKind.Teacher &&
                  (onlyUserId == null || member.UserId == onlyUserId)
            join workspace in context.Workspaces on member.UserId equals workspace.OwnerUserId
            where workspace.OrganizationId == organizationId
            select new
            {
                member.UserId,
                WorkspaceId = workspace.Id,
                member.User.FullName,
                member.User.Email,
                member.IsActive,
                member.MaySeeEarnings
            }).ToListAsync();

        return rows
            .Select(row => new OrganizationTeacher(row.UserId, row.WorkspaceId,
                string.IsNullOrWhiteSpace(row.FullName) ? row.Email ?? "Teacher" : row.FullName,
                row.Email, row.IsActive, row.MaySeeEarnings))
            .OrderBy(teacher => teacher.FullName)
            .ToList();
    }

    // A teacher of the caller's own organization, else "not found". Every
    // organization action that names a teacher goes through this.
    public static async Task<OrganizationTeacher> RequireTeacherAsync(
        ApplicationDbContext context, OrganizationScope scope, string? teacherUserId)
    {
        var teacher = string.IsNullOrWhiteSpace(teacherUserId)
            ? null
            : (await TeachersAsync(context, scope.OrganizationId, teacherUserId)).FirstOrDefault();

        return teacher ?? throw Error(404, "That teacher was not found in your organization.");
    }

    // The same for a group: it must belong to one of the organization's
    // teachers. Tracked, so the caller may change it.
    public static async Task<Group> RequireGroupAsync(
        ApplicationDbContext context, OrganizationScope scope, int groupId) =>
        await context.Groups.FirstOrDefaultAsync(group =>
            group.Id == groupId && group.Workspace.OrganizationId == scope.OrganizationId)
        ?? throw Error(404, "That group was not found in your organization.");

    // "{teacher} · {organization}", within the workspace name's 150.
    public static string WorkspaceName(string teacherName, string organizationName)
    {
        const int max = 150;
        var teacher = teacherName.Trim();
        var name = $"{teacher} · {organizationName.Trim()}";

        if (name.Length <= max) return name;

        var keep = max - teacher.Length - 3;
        return keep > 0
            ? $"{teacher} · {organizationName.Trim()[..Math.Min(keep, organizationName.Trim().Length)]}"
            : teacher[..Math.Min(max, teacher.Length)];
    }

    // ---------------------------------------------------------- assistants

    // Assistants join only their own side. An organization's teachers take
    // its active assistants, each of whom helps one teacher at a time.
    // Independent teachers never take an organization account. Null when the
    // account may assist in this workspace.
    public static async Task<string?> AssistantProblemAsync(
        ApplicationDbContext context, int workspaceId, string assistantUserId)
    {
        var organizationId = await context.Workspaces
            .Where(workspace => workspace.Id == workspaceId)
            .Select(workspace => workspace.OrganizationId)
            .FirstOrDefaultAsync();

        var member = await MemberAsync(context, assistantUserId);

        if (organizationId is null)
        {
            return member is null
                ? null
                : "This account belongs to an organization and can only help its teachers.";
        }

        if (member is null || member.OrganizationId != organizationId ||
            member.Kind != OrganizationMemberKind.Assistant || !member.IsActive)
        {
            return "Choose an active assistant of your organization.";
        }

        var busy = await context.GroupMembers.AnyAsync(row =>
            row.UserId == assistantUserId &&
            row.Role == GroupRole.Assistant &&
            row.Status == GroupMemberStatus.Active &&
            !row.Group.IsArchived &&
            row.Group.WorkspaceId != workspaceId);

        return busy ? "This assistant is already helping another teacher." : null;
    }

    public static async Task EnsureAssistantAllowedAsync(
        ApplicationDbContext context, int workspaceId, string assistantUserId)
    {
        if (await AssistantProblemAsync(context, workspaceId, assistantUserId) is { } problem)
        {
            throw new ValidationException(problem);
        }
    }

    // ------------------------------------------------------------ switching

    // A switched-off organization's staff lose its groups at once, while
    // students keep what they paid for. These memberships still open a group;
    // group pages authorize from membership rows, not from a workspace.
    public static IQueryable<GroupMember> StillOpen(this IQueryable<GroupMember> members) =>
        members.Where(member => member.Role == GroupRole.Student ||
                                member.Group.Workspace.OrganizationId == null ||
                                member.Group.Workspace.IsActive);

    // The same for a check that rests on the group's owner: true when the
    // group is an organization's and its workspace is switched off.
    public static Task<bool> IsClosedAsync(ApplicationDbContext context, int workspaceId) =>
        context.Workspaces.AnyAsync(workspace =>
            workspace.Id == workspaceId && workspace.OrganizationId != null && !workspace.IsActive);

    // True for the owner, a manager, a teacher or an assistant of an
    // organization that is switched off. They can't sign in.
    public static Task<bool> IsSwitchedOffAsync(ApplicationDbContext context, string userId) =>
        context.OrganizationMembers.AnyAsync(member =>
            member.UserId == userId && !member.Organization.IsActive);

    // Switching an organization off closes its teachers' workspaces with it;
    // switching it on reopens those of the teachers still active in it.
    public static async Task SetActiveAsync(ApplicationDbContext context, int organizationId, bool active)
    {
        var organization = await context.Organizations.FirstAsync(item => item.Id == organizationId);
        organization.IsActive = active;

        var teachers = await context.OrganizationMembers
            .Where(member => member.OrganizationId == organizationId &&
                             member.Kind == OrganizationMemberKind.Teacher && member.IsActive)
            .Select(member => member.UserId)
            .ToListAsync();

        foreach (var workspace in await context.Workspaces
                     .Where(item => item.OrganizationId == organizationId)
                     .ToListAsync())
        {
            workspace.IsActive = active && teachers.Contains(workspace.OwnerUserId);
        }

        // A new stamp signs its people out within a minute.
        if (!active)
        {
            foreach (var account in await context.Users
                         .Where(user => context.OrganizationMembers.Any(member =>
                             member.OrganizationId == organizationId && member.UserId == user.Id))
                         .ToListAsync())
            {
                account.SecurityStamp = Guid.NewGuid().ToString();
                account.ConcurrencyStamp = Guid.NewGuid().ToString();
            }
        }

        await context.SaveChangesAsync();
    }

    private static OrganizationOperationException Error(int status, string message) => new(status, message);
}
