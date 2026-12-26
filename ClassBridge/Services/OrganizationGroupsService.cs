using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// The organization's groups: listed by teacher, created for one, renamed,
// archived and given to another teacher. Prices and billing stay with the
// teacher.
public sealed class OrganizationGroupsService(
    IDbContextFactory<ApplicationDbContext> contextFactory,
    GroupService groups,
    GroupHandoverService handover,
    AuthenticationStateProvider authentication) : IOrganizationGroupsGateway
{
    public async Task<OrganizationGroupsView> GetAsync()
    {
        var user = await UserAsync();
        await using var db = await contextFactory.CreateDbContextAsync();
        var scope = await OrganizationAccess.ResolveAsync(db, user);

        if (!scope.Allows(OrganizationPermission.Groups) && !scope.Allows(OrganizationPermission.Money))
            throw Error(403, "You don't have permission to see the organization's groups.");

        var teachers = await OrganizationAccess.TeachersAsync(db, scope.OrganizationId);
        var workspaceIds = teachers.Select(t => t.WorkspaceId).ToList();

        var subjects = await db.Subjects.AsNoTracking()
            .Where(s => workspaceIds.Contains(s.WorkspaceId))
            .OrderBy(s => s.Name)
            .Select(s => new { s.WorkspaceId, s.Id, s.Name, s.IsArchived })
            .ToListAsync();
        var terms = await db.AcademicTerms.AsNoTracking()
            .Where(t => workspaceIds.Contains(t.WorkspaceId))
            .OrderByDescending(t => t.StartsOn)
            .Select(t => new { t.WorkspaceId, t.Id, t.Name, t.IsArchived })
            .ToListAsync();

        var now = DateTime.UtcNow;
        var rows = await db.Groups.AsNoTracking()
            .Where(g => workspaceIds.Contains(g.WorkspaceId))
            .OrderBy(g => g.IsArchived).ThenBy(g => g.Name)
            .Select(g => new
            {
                g.Id, g.Name, g.Description, g.WorkspaceId, g.SubjectId,
                SubjectName = g.Subject != null ? g.Subject.Name : null,
                g.TermId,
                TermName = g.Term != null ? g.Term.Name : null,
                g.BillingInterval, g.JoinFeeEgp, g.IsArchived, g.JoinToken,
                IsSuspended = g.SuspendedAtUtc != null,
                Students = g.Members.Count(m => m.Status == GroupMemberStatus.Active && m.Role == GroupRole.Student),
                PaidUp = g.Members.Count(m => m.Status == GroupMemberStatus.Active && m.Role == GroupRole.Student &&
                                              m.PaidUntilUtc > now)
            })
            .ToListAsync();

        var groupIds = rows.Select(r => r.Id).ToList();
        var assistants = await db.GroupMembers.AsNoTracking()
            .Where(m => groupIds.Contains(m.GroupId) && m.Role == GroupRole.Assistant &&
                        m.Status == GroupMemberStatus.Active)
            .Select(m => new { m.GroupId, Name = m.User.FullName, m.User.Email })
            .ToListAsync();

        var shareLinks = scope.Allows(OrganizationPermission.Groups);
        var items = rows.Select(r =>
        {
            var teacher = teachers.First(t => t.WorkspaceId == r.WorkspaceId);
            return new OrganizationGroupItem(
                r.Id, r.Name, r.Description, teacher.UserId, teacher.FullName,
                r.SubjectId, r.SubjectName, r.TermId, r.TermName,
                r.BillingInterval, r.JoinFeeEgp, r.Students, r.PaidUp,
                assistants.Where(a => a.GroupId == r.Id)
                    .Select(a => string.IsNullOrWhiteSpace(a.Name) ? a.Email ?? "" : a.Name)
                    .OrderBy(n => n).ToList(),
                r.IsArchived, r.IsSuspended,
                shareLinks && !r.IsArchived ? "/join/" + r.JoinToken : null);
        }).ToList();

        var options = teachers.Select(t => new OrganizationTeacherOption(
            t.UserId, t.FullName, t.IsActive,
            subjects.Where(s => s.WorkspaceId == t.WorkspaceId)
                .Select(s => new OrganizationCatalogOption(s.Id, s.Name, s.IsArchived)).ToList(),
            terms.Where(x => x.WorkspaceId == t.WorkspaceId)
                .Select(x => new OrganizationCatalogOption(x.Id, x.Name, x.IsArchived)).ToList())).ToList();

        var requests = await db.GroupPriceRequests.AsNoTracking()
            .Where(r => r.OrganizationId == scope.OrganizationId)
            .OrderByDescending(r => r.CreatedAtUtc)
            .Take(100)
            .Select(r => new
            {
                Request = r,
                GroupName = r.Group.Name,
                RequestedBy = db.Users.Where(u => u.Id == r.RequestedByUserId)
                    .Select(u => u.FullName).FirstOrDefault()
            })
            .ToListAsync();
        var history = requests.Select(row => new PriceRequestItem(
            row.Request.Id, row.Request.GroupId, row.GroupName, scope.OrganizationName,
            teachers.FirstOrDefault(t => t.UserId == row.Request.TeacherUserId)?.FullName ?? "",
            row.RequestedBy ?? "", row.Request.BillingInterval, row.Request.OldFeeEgp,
            row.Request.RequestedFeeEgp, row.Request.Note, row.Request.Status,
            DateTime.SpecifyKind(row.Request.CreatedAtUtc, DateTimeKind.Utc),
            row.Request.AnsweredAtUtc is { } answered ? DateTime.SpecifyKind(answered, DateTimeKind.Utc) : null,
            row.Request.AnswerNote)).ToList();

        return new OrganizationGroupsView(options, items, history);
    }

    public async Task<int> CreateAsync(string teacherUserId, SaveGroupRequest request)
    {
        var user = await UserAsync();
        await using var db = await contextFactory.CreateDbContextAsync();
        var scope = await OrganizationAccess.ResolveAsync(db, user, OrganizationPermission.Groups);
        var teacher = await OrganizationAccess.RequireTeacherAsync(db, scope, teacherUserId);
        if (!teacher.IsActive) throw Error(409, "Restore this teacher's account first.");

        // The teacher adds assistants themselves.
        request.AssistantUserIds = null;
        var groupId = await groups.CreateForTeacherAsync(db, user, teacher.WorkspaceId, teacher.UserId, request);

        OrganizationAudit.Add(db, scope.OrganizationId, user, "group.create", "Group",
            groupId.ToString(), request.Name.Trim(), teacher.FullName);
        await db.SaveChangesAsync();
        return groupId;
    }

    public async Task UpdateAsync(int groupId, OrganizationGroupDetails details)
    {
        var user = await UserAsync();
        details.Name = (details.Name ?? "").Trim();
        details.Description = string.IsNullOrWhiteSpace(details.Description) ? null : details.Description.Trim();

        var problems = new List<ValidationResult>();
        if (!Validator.TryValidateObject(details, new ValidationContext(details), problems, validateAllProperties: true))
            throw Error(400, string.Join(" ", problems.Select(p => p.ErrorMessage)));

        await using var db = await contextFactory.CreateDbContextAsync();
        var scope = await OrganizationAccess.ResolveAsync(db, user, OrganizationPermission.Groups);
        var group = await OrganizationAccess.RequireGroupAsync(db, scope, groupId);

        var (subjectName, termName) = await GroupService.CheckCatalogAsync(db, group.WorkspaceId,
            new SaveGroupRequest { SubjectId = details.SubjectId, TermId = details.TermId }, group);

        var changes = new List<string>();
        if (group.Name != details.Name) changes.Add($"name \"{group.Name}\" → \"{details.Name}\"");
        if (group.SubjectId != details.SubjectId) changes.Add("subject → " + (subjectName ?? "none"));
        if (group.TermId != details.TermId) changes.Add("term → " + (termName ?? "none"));
        if (group.Description != details.Description) changes.Add("description");
        if (changes.Count == 0) return;

        group.Name = details.Name;
        group.Description = details.Description;
        group.SubjectId = details.SubjectId;
        group.TermId = details.TermId;
        group.UpdatedAtUtc = DateTime.UtcNow;
        WorkspaceAudit.Add(db, group.WorkspaceId, user, "group.update", "Group",
            group.Id.ToString(), group.Name, string.Join("; ", changes));
        OrganizationAudit.Add(db, scope.OrganizationId, user, "group.update", "Group",
            group.Id.ToString(), group.Name, string.Join("; ", changes));
        await db.SaveChangesAsync();
    }

    public async Task SetArchivedAsync(int groupId, bool archived)
    {
        var user = await UserAsync();
        await using var db = await contextFactory.CreateDbContextAsync();
        var scope = await OrganizationAccess.ResolveAsync(db, user, OrganizationPermission.Groups);
        var group = await OrganizationAccess.RequireGroupAsync(db, scope, groupId);
        if (group.IsArchived == archived) return;

        // A removed teacher keeps no open groups.
        if (!archived && !(await OrganizationAccess.TeachersAsync(db, scope.OrganizationId, group.OwnerUserId))
                .Any(t => t.IsActive))
            throw Error(409, "Restore this teacher's account first.");

        await GroupService.ArchiveAsync(db, user, group, archived);
        OrganizationAudit.Add(db, scope.OrganizationId, user, archived ? "group.archive" : "group.restore",
            "Group", group.Id.ToString(), group.Name);
        await db.SaveChangesAsync();
    }

    public async Task ChangeTeacherAsync(int groupId, string teacherUserId)
    {
        var user = await UserAsync();
        await using var db = await contextFactory.CreateDbContextAsync();
        var scope = await OrganizationAccess.ResolveAsync(db, user, OrganizationPermission.Groups);

        await handover.MoveAsync(user, scope, groupId, teacherUserId);
    }

    private async Task<ClaimsPrincipal> UserAsync() =>
        (await authentication.GetAuthenticationStateAsync()).User;

    private static OrganizationOperationException Error(int status, string message) => new(status, message);
}
