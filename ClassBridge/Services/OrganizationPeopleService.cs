using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// The organization's people: teachers, assistants and managers, created,
// switched on and off and given new passwords by its owner and managers.
public sealed class OrganizationPeopleService(
    IDbContextFactory<ApplicationDbContext> contextFactory,
    IServiceScopeFactory scopes,
    AuthenticationStateProvider authentication) : IOrganizationPeopleGateway
{
    public async Task<OrganizationPeople> GetAsync()
    {
        var user = await UserAsync();
        await using var db = await contextFactory.CreateDbContextAsync();
        var scope = await OrganizationAccess.ResolveAsync(db, user);

        // Money managers need the list for the earnings switch.
        if (!scope.Allows(OrganizationPermission.People) && !scope.Allows(OrganizationPermission.Money))
            throw Error(403, "You don't have permission to see the organization's people.");

        var teachers = await OrganizationAccess.TeachersAsync(db, scope.OrganizationId);
        var workspaceIds = teachers.Select(t => t.WorkspaceId).ToList();
        var teacherIds = teachers.Select(t => t.UserId).ToList();

        var groups = await db.Groups.AsNoTracking()
            .Where(g => workspaceIds.Contains(g.WorkspaceId) && !g.IsArchived)
            .Select(g => g.WorkspaceId)
            .ToListAsync();
        var students = await db.GroupMembers.AsNoTracking()
            .Where(m => workspaceIds.Contains(m.Group.WorkspaceId) && !m.Group.IsArchived &&
                        m.Role == GroupRole.Student && m.Status == GroupMemberStatus.Active)
            .Select(m => new { m.Group.WorkspaceId, m.UserId })
            .Distinct()
            .ToListAsync();
        var disabledTeachers = await db.Users.AsNoTracking()
            .Where(u => teacherIds.Contains(u.Id) && u.IsDisabled)
            .Select(u => u.Id)
            .ToListAsync();

        var others = await db.OrganizationMembers.AsNoTracking()
            .Where(m => m.OrganizationId == scope.OrganizationId &&
                        (m.Kind == OrganizationMemberKind.Assistant || m.Kind == OrganizationMemberKind.Manager))
            .Select(m => new
            {
                m.UserId, m.Kind, m.IsActive,
                m.CanManagePeople, m.CanManageGroups, m.CanManageMoney, m.CanSendAnnouncements,
                m.User.FullName, m.User.Email, m.User.IsDisabled
            })
            .ToListAsync();

        var assistantIds = others.Where(o => o.Kind == OrganizationMemberKind.Assistant)
            .Select(o => o.UserId).ToList();
        var helping = await db.GroupMembers.AsNoTracking()
            .Where(m => assistantIds.Contains(m.UserId) && m.Role == GroupRole.Assistant &&
                        m.Status == GroupMemberStatus.Active && !m.Group.IsArchived &&
                        workspaceIds.Contains(m.Group.WorkspaceId))
            .Select(m => new { m.UserId, m.Group.WorkspaceId })
            .ToListAsync();

        var teacherItems = teachers.Select(t => new OrganizationTeacherItem(
            t.UserId, t.FullName, t.Email ?? "", t.IsActive,
            t.IsActive && disabledTeachers.Contains(t.UserId), t.MaySeeEarnings,
            groups.Count(id => id == t.WorkspaceId),
            students.Count(s => s.WorkspaceId == t.WorkspaceId))).ToList();

        var assistants = others
            .Where(o => o.Kind == OrganizationMemberKind.Assistant)
            .Select(o =>
            {
                var rows = helping.Where(h => h.UserId == o.UserId).ToList();
                var workspaceId = rows.Count > 0 ? rows[0].WorkspaceId : (int?)null;
                return new OrganizationAssistantItem(
                    o.UserId, Display(o.FullName, o.Email), o.Email ?? "", o.IsActive,
                    o.IsActive && o.IsDisabled,
                    teachers.FirstOrDefault(t => t.WorkspaceId == workspaceId)?.FullName,
                    rows.Count);
            })
            .OrderBy(a => a.Name)
            .ToList();

        var managers = scope.IsOwner
            ? others.Where(o => o.Kind == OrganizationMemberKind.Manager)
                .Select(o => new OrganizationManagerItem(
                    o.UserId, Display(o.FullName, o.Email), o.Email ?? "", o.IsActive,
                    o.IsActive && o.IsDisabled,
                    o.CanManagePeople, o.CanManageGroups, o.CanManageMoney, o.CanSendAnnouncements))
                .OrderBy(m => m.Name)
                .ToList()
            : null;

        return new OrganizationPeople(teacherItems, assistants, managers);
    }

    public async Task<CreatedStaffAccount> CreateAsync(OrganizationMemberKind kind, NewOrganizationPerson request)
    {
        var user = await UserAsync();
        var (role, permission) = kind switch
        {
            OrganizationMemberKind.Teacher => (AppRoles.Teacher, OrganizationPermission.People),
            OrganizationMemberKind.Assistant => (AppRoles.Assistant, OrganizationPermission.People),
            OrganizationMemberKind.Manager => (AppRoles.OrganizationManager, OrganizationPermission.Owner),
            _ => throw Error(400, "Choose a teacher, an assistant or a manager.")
        };

        request.FullName = (request.FullName ?? "").Trim();
        request.Email = (request.Email ?? "").Trim();
        Validate(request);

        // A fresh scope, so a long-lived page never reuses a tracked account.
        await using var serviceScope = scopes.CreateAsyncScope();
        var services = serviceScope.ServiceProvider;
        var db = services.GetRequiredService<ApplicationDbContext>();
        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = services.GetRequiredService<RoleManager<IdentityRole>>();

        var scope = await OrganizationAccess.ResolveAsync(db, user, permission);
        if (kind == OrganizationMemberKind.Teacher && request.MaySeeEarnings &&
            !scope.Allows(OrganizationPermission.Money))
            throw Error(403, "Only someone who manages money can let a teacher see earnings.");

        if (await users.FindByEmailAsync(request.Email) is not null)
            throw Error(409, "An account already uses this email address. Only new accounts can join an organization.");

        var organization = await db.Organizations.AsNoTracking().FirstAsync(o => o.Id == scope.OrganizationId);
        var password = string.IsNullOrEmpty(request.Password) ? TemporaryPassword.New() : request.Password;
        var now = DateTime.UtcNow;
        var account = new ApplicationUser
        {
            UserName = request.Email,
            Email = request.Email,
            FullName = request.FullName,
            RequestedRole = role,
            RegistrationStatus = 1,
            CreatedAtUtc = now
        };

        // All together: an account never exists without its place.
        await using var transaction = await db.Database.BeginTransactionAsync();
        Require(await users.CreateAsync(account, password));
        // Program.cs only seeds roles in Development, so create if missing.
        if (!await roles.RoleExistsAsync(role)) Require(await roles.CreateAsync(new IdentityRole(role)));
        Require(await users.AddToRoleAsync(account, role));
        Require(await users.AddClaimAsync(account, new Claim(StaffClaims.TempPassword, "1")));

        var manager = kind == OrganizationMemberKind.Manager;
        db.OrganizationMembers.Add(new OrganizationMember
        {
            OrganizationId = organization.Id,
            UserId = account.Id,
            Kind = kind,
            CanManagePeople = manager && request.CanManagePeople,
            CanManageGroups = manager && request.CanManageGroups,
            CanManageMoney = manager && request.CanManageMoney,
            CanSendAnnouncements = manager && request.CanSendAnnouncements,
            MaySeeEarnings = kind == OrganizationMemberKind.Teacher && request.MaySeeEarnings,
            CreatedAtUtc = now
        });

        if (kind == OrganizationMemberKind.Teacher)
        {
            var address = organization.Address.Length > 250 ? organization.Address[..250] : organization.Address;
            var workspace = new Workspace
            {
                Name = OrganizationAccess.WorkspaceName(account.FullName, organization.Name),
                OwnerUserId = account.Id,
                OrganizationId = organization.Id,
                IsActive = true,
                Address = address,
                ContactPhone = organization.Phone,
                TimeZoneId = organization.TimeZoneId,
                CreatedAtUtc = now
            };
            workspace.Members.Add(new WorkspaceMember { UserId = account.Id, IsActive = true, JoinedAtUtc = now });
            db.Workspaces.Add(workspace);
        }

        OrganizationAudit.Add(db, organization.Id, user, "person.create", "User", account.Id, account.FullName,
            kind.ToString());
        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        return new CreatedStaffAccount(account.FullName, request.Email, password);
    }

    public async Task SetActiveAsync(string userId, bool active)
    {
        var user = await UserAsync();
        await using var serviceScope = scopes.CreateAsyncScope();
        var services = serviceScope.ServiceProvider;
        var db = services.GetRequiredService<ApplicationDbContext>();
        var users = services.GetRequiredService<UserManager<ApplicationUser>>();

        var (scope, member, account) = await PersonAsync(db, users, user, userId);
        if (member.IsActive == active) return;

        // An organization never overrides ClassBridge's own block.
        if (!active && account.IsDisabled)
            throw Error(409, "ClassBridge has disabled this account. Contact ClassBridge support.");

        var now = DateTime.UtcNow;
        await using var transaction = await db.Database.BeginTransactionAsync();

        if (member.Kind == OrganizationMemberKind.Teacher)
        {
            var workspace = await db.Workspaces.FirstOrDefaultAsync(w =>
                w.OrganizationId == scope.OrganizationId && w.OwnerUserId == userId);
            if (workspace is not null)
            {
                if (!active && await db.Groups.AnyAsync(g => g.WorkspaceId == workspace.Id && !g.IsArchived))
                    throw Error(409, "Give this teacher's groups to another teacher, or archive them, first.");

                workspace.IsActive = active;
                var row = await db.WorkspaceMembers.FirstOrDefaultAsync(m =>
                    m.WorkspaceId == workspace.Id && m.UserId == userId);
                if (row is not null) row.IsActive = active;
            }
        }
        else if (member.Kind == OrganizationMemberKind.Assistant && !active)
        {
            // A removed assistant leaves every group they helped with.
            var rows = await db.GroupMembers
                .Where(m => m.UserId == userId && m.Role == GroupRole.Assistant &&
                            m.Status == GroupMemberStatus.Active &&
                            m.Group.Workspace.OrganizationId == scope.OrganizationId)
                .Select(m => new { Member = m, m.Group.WorkspaceId, GroupName = m.Group.Name })
                .ToListAsync();
            foreach (var row in rows)
            {
                row.Member.Status = GroupMemberStatus.Removed;
                row.Member.LeftAtUtc = now;
                WorkspaceAudit.Add(db, row.WorkspaceId, user, "staff.unassign", "Member",
                    userId, account.FullName, row.GroupName);
            }
        }

        member.IsActive = active;
        account.IsDisabled = !active;
        account.DisabledAtUtc = active ? null : now;
        OrganizationAudit.Add(db, scope.OrganizationId, user, active ? "person.restore" : "person.disable",
            "User", userId, account.FullName);
        Require(await users.UpdateAsync(account));
        // A new stamp signs the person out everywhere within a minute.
        Require(await users.UpdateSecurityStampAsync(account));
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }

    public async Task<CreatedStaffAccount> ResetPasswordAsync(string userId)
    {
        var user = await UserAsync();
        await using var serviceScope = scopes.CreateAsyncScope();
        var services = serviceScope.ServiceProvider;
        var db = services.GetRequiredService<ApplicationDbContext>();
        var users = services.GetRequiredService<UserManager<ApplicationUser>>();

        var (scope, member, account) = await PersonAsync(db, users, user, userId);
        if (!member.IsActive) throw Error(400, "Restore this account before giving it a new password.");

        var password = TemporaryPassword.New();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var token = await users.GeneratePasswordResetTokenAsync(account);
        // This also changes the security stamp, signing other devices out.
        Require(await users.ResetPasswordAsync(account, token, password));
        if (!(await users.GetClaimsAsync(account)).Any(c => c.Type == StaffClaims.TempPassword))
            Require(await users.AddClaimAsync(account, new Claim(StaffClaims.TempPassword, "1")));
        Require(await users.SetLockoutEndDateAsync(account, null));
        Require(await users.ResetAccessFailedCountAsync(account));
        OrganizationAudit.Add(db, scope.OrganizationId, user, "person.password", "User", userId, account.FullName);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        return new CreatedStaffAccount(account.FullName, account.Email ?? "", password);
    }

    public async Task SetPermissionsAsync(string userId, ManagerPermissions permissions)
    {
        var user = await UserAsync();
        await using var db = await contextFactory.CreateDbContextAsync();
        var scope = await OrganizationAccess.ResolveAsync(db, user, OrganizationPermission.Owner);
        var member = await db.OrganizationMembers.Include(m => m.User).FirstOrDefaultAsync(m =>
                m.OrganizationId == scope.OrganizationId && m.UserId == userId &&
                m.Kind == OrganizationMemberKind.Manager)
            ?? throw Error(404, "That manager was not found in your organization.");

        member.CanManagePeople = permissions.CanManagePeople;
        member.CanManageGroups = permissions.CanManageGroups;
        member.CanManageMoney = permissions.CanManageMoney;
        member.CanSendAnnouncements = permissions.CanSendAnnouncements;
        OrganizationAudit.Add(db, scope.OrganizationId, user, "person.permissions", "User", userId,
            member.User.FullName, string.Join(", ", new[]
            {
                permissions.CanManagePeople ? "people" : null,
                permissions.CanManageGroups ? "groups" : null,
                permissions.CanManageMoney ? "money" : null,
                permissions.CanSendAnnouncements ? "announcements" : null
            }.Where(p => p is not null)));
        await db.SaveChangesAsync();
    }

    // Read on every request, so it takes effect without signing anyone out.
    public async Task SetMaySeeEarningsAsync(string userId, bool allowed)
    {
        var user = await UserAsync();
        await using var db = await contextFactory.CreateDbContextAsync();
        var scope = await OrganizationAccess.ResolveAsync(db, user, OrganizationPermission.Money);
        var member = await db.OrganizationMembers.Include(m => m.User).FirstOrDefaultAsync(m =>
                m.OrganizationId == scope.OrganizationId && m.UserId == userId &&
                m.Kind == OrganizationMemberKind.Teacher)
            ?? throw Error(404, "That teacher was not found in your organization.");

        if (member.MaySeeEarnings == allowed) return;
        member.MaySeeEarnings = allowed;
        OrganizationAudit.Add(db, scope.OrganizationId, user,
            allowed ? "earnings.show" : "earnings.hide", "User", userId, member.User.FullName);
        await db.SaveChangesAsync();
    }

    public async Task<OrganizationSettings> GetSettingsAsync()
    {
        var user = await UserAsync();
        await using var db = await contextFactory.CreateDbContextAsync();
        var scope = await OrganizationAccess.ResolveAsync(db, user, OrganizationPermission.Owner);
        var item = await db.Organizations.AsNoTracking().FirstAsync(o => o.Id == scope.OrganizationId);

        return new OrganizationSettings
        {
            Name = item.Name,
            Address = item.Address,
            PlacesCount = item.PlacesCount,
            Phone = item.Phone,
            SecondPhone = item.SecondPhone,
            ThirdPhone = item.ThirdPhone
        };
    }

    public async Task SaveSettingsAsync(OrganizationSettings settings)
    {
        var user = await UserAsync();
        settings.Name = (settings.Name ?? "").Trim();
        settings.Address = (settings.Address ?? "").Trim();
        settings.Phone = (settings.Phone ?? "").Trim();
        settings.SecondPhone = Optional(settings.SecondPhone);
        settings.ThirdPhone = Optional(settings.ThirdPhone);
        Validate(settings);

        await using var db = await contextFactory.CreateDbContextAsync();
        var scope = await OrganizationAccess.ResolveAsync(db, user, OrganizationPermission.Owner);
        var item = await db.Organizations.FirstAsync(o => o.Id == scope.OrganizationId);
        var oldName = item.Name;

        item.Name = settings.Name;
        item.Address = settings.Address;
        item.PlacesCount = settings.PlacesCount;
        item.Phone = settings.Phone;
        item.SecondPhone = settings.SecondPhone;
        item.ThirdPhone = settings.ThirdPhone;

        if (oldName != item.Name)
        {
            // Rename only workspaces still carrying the name we gave them.
            var workspaces = await db.Workspaces.Include(w => w.OwnerUser)
                .Where(w => w.OrganizationId == item.Id)
                .ToListAsync();
            foreach (var workspace in workspaces.Where(w =>
                         w.Name == OrganizationAccess.WorkspaceName(w.OwnerUser.FullName, oldName)))
            {
                workspace.Name = OrganizationAccess.WorkspaceName(workspace.OwnerUser.FullName, item.Name);
                // An open settings form must not put the old name back.
                workspace.SettingsVersion = Guid.NewGuid();
            }
        }

        OrganizationAudit.Add(db, item.Id, user, "organization.update", "Organization",
            item.Id.ToString(), item.Name);
        await db.SaveChangesAsync();
    }

    // A person of the caller's organization the caller may manage: the owner
    // manages everyone but themself, People managers teachers and assistants.
    private static async Task<(OrganizationScope, OrganizationMember, ApplicationUser)> PersonAsync(
        ApplicationDbContext db, UserManager<ApplicationUser> users, ClaimsPrincipal user, string userId)
    {
        var scope = await OrganizationAccess.ResolveAsync(db, user);
        var member = await db.OrganizationMembers.FirstOrDefaultAsync(m =>
                         m.OrganizationId == scope.OrganizationId && m.UserId == userId)
                     ?? throw Error(404, "That person was not found in your organization.");

        if (member.Kind == OrganizationMemberKind.Owner)
            throw Error(403, "The owner's account is not managed here.");

        var needed = member.Kind == OrganizationMemberKind.Manager
            ? OrganizationPermission.Owner
            : OrganizationPermission.People;
        if (!scope.Allows(needed))
            throw Error(403, "You don't have permission to do this. Ask the organization's owner.");

        var account = await users.FindByIdAsync(userId)
                      ?? throw Error(404, "That person was not found in your organization.");

        // A platform admin's account is ClassBridge's to manage.
        if (await users.IsInRoleAsync(account, AppRoles.Admin))
            throw Error(403, "ClassBridge manages this account.");

        return (scope, member, account);
    }

    private async Task<ClaimsPrincipal> UserAsync() =>
        (await authentication.GetAuthenticationStateAsync()).User;

    private static string Display(string? name, string? email) =>
        string.IsNullOrWhiteSpace(name) ? email ?? "" : name;

    private static string? Optional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static void Validate(object request)
    {
        var problems = new List<ValidationResult>();
        if (!Validator.TryValidateObject(request, new ValidationContext(request), problems, validateAllProperties: true))
            throw Error(400, string.Join(" ", problems.Select(p => p.ErrorMessage)));
    }

    private static void Require(IdentityResult result)
    {
        if (!result.Succeeded) throw Error(400, string.Join(" ", result.Errors.Select(e => e.Description)));
    }

    private static OrganizationOperationException Error(int status, string message) => new(status, message);
}
