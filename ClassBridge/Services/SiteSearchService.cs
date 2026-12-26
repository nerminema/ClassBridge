using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// People, groups and lessons for the top search bar. Every result links to a
// page the viewer may already open, so search never shows more than the site.
public sealed class SiteSearchService(IDbContextFactory<ApplicationDbContext> contextFactory)
{
    private const int PerKind = 5;

    public async Task<List<SearchHit>> SearchAsync(ClaimsPrincipal user, string? term)
    {
        term = term?.Trim();
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);

        if (userId is null || term is null || term.Length is < 2 or > 100)
        {
            return [];
        }

        await using var db = await contextFactory.CreateDbContextAsync();

        if (user.IsInRole(AppRoles.Admin)) return await AdminAsync(db, term);
        if (user.IsInRole(AppRoles.Organization) || user.IsInRole(AppRoles.OrganizationManager))
            return await OrganizationAsync(db, user, term);
        if (user.IsInRole(AppRoles.Teacher)) return await TeacherAsync(db, userId, term);
        if (user.IsInRole(AppRoles.Assistant)) return await AssistantAsync(db, userId, term);
        if (user.IsInRole(AppRoles.Student)) return await StudentAsync(db, userId, term);
        if (user.IsInRole(AppRoles.Parent)) return await ParentAsync(db, userId, term);
        return [];
    }

    private static async Task<List<SearchHit>> AdminAsync(ApplicationDbContext db, string term)
    {
        var users = await db.Users.AsNoTracking()
            .Where(u => u.FullName.Contains(term) || (u.Email != null && u.Email.Contains(term)))
            .OrderBy(u => u.FullName).Take(PerKind)
            .Select(u => new { u.Id, u.FullName, u.Email })
            .ToListAsync();

        var groups = await db.Groups.AsNoTracking()
            .Where(g => g.Name.Contains(term))
            .OrderBy(g => g.Name).Take(PerKind)
            .Select(g => new { g.Id, g.Name })
            .ToListAsync();

        // Admins have no lesson pages; the group's inspection page lists them.
        var lessons = await db.Lessons.AsNoTracking()
            .Where(l => !l.IsArchived && l.GroupId != null && l.Title.Contains(term))
            .OrderBy(l => l.Title).Take(PerKind)
            .Select(l => new { l.Title, GroupId = l.GroupId!.Value, GroupName = l.Group!.Name })
            .ToListAsync();

        return
        [
            .. users.Select(u => new SearchHit("user", u.FullName, u.Email, $"/admin/users/{u.Id}")),
            .. groups.Select(g => new SearchHit("group", g.Name, null, $"/admin/groups/{g.Id}")),
            .. lessons.Select(l => new SearchHit("lesson", l.Title, l.GroupName, $"/admin/groups/{l.GroupId}"))
        ];
    }

    private static async Task<List<SearchHit>> TeacherAsync(ApplicationDbContext db, string userId, string term)
    {
        var owned = await db.Workspaces
            .Where(w => w.IsActive && w.OwnerUserId == userId &&
                        w.Members.Any(m => m.UserId == userId && m.IsActive))
            .OrderBy(w => w.Id)
            .Select(w => (int?)w.Id)
            .FirstOrDefaultAsync();

        if (owned is not { } workspaceId) return [];

        var students = await db.Students.AsNoTracking()
            .Where(s => s.WorkspaceId == workspaceId && !s.IsArchived &&
                        (s.FullName.Contains(term) || s.StudentCode.Contains(term) ||
                         (s.Email != null && s.Email.Contains(term))))
            .OrderBy(s => s.FullName).Take(PerKind)
            .Select(s => new { s.Id, s.FullName })
            .ToListAsync();

        // The same parents the Parents page lists.
        var parents = await db.Users.AsNoTracking()
            .Where(u => (u.FullName.Contains(term) || (u.Email != null && u.Email.Contains(term))) &&
                        db.UserRoles.Any(link => link.UserId == u.Id &&
                            db.Roles.Any(r => r.Id == link.RoleId && r.Name == AppRoles.Parent)) &&
                        (db.WorkspaceMembers.Any(m => m.WorkspaceId == workspaceId && m.UserId == u.Id && m.IsActive) ||
                         db.Users.Any(c => c.ParentUserId == u.Id &&
                             (c.ParentLinkStatus == ParentLinks.Pending || c.ParentLinkStatus == ParentLinks.Confirmed) &&
                             db.Students.Any(s => s.WorkspaceId == workspaceId && s.UserId == c.Id))))
            .OrderBy(u => u.FullName).Take(PerKind)
            .Select(u => new { u.Id, u.FullName })
            .ToListAsync();

        var assistants = await db.Users.AsNoTracking()
            .Where(u => (u.FullName.Contains(term) || (u.Email != null && u.Email.Contains(term))) &&
                        db.UserRoles.Any(link => link.UserId == u.Id &&
                            db.Roles.Any(r => r.Id == link.RoleId && r.Name == AppRoles.Assistant)) &&
                        db.WorkspaceMembers.Any(m => m.WorkspaceId == workspaceId && m.UserId == u.Id && m.IsActive))
            .OrderBy(u => u.FullName).Take(PerKind)
            .Select(u => u.FullName)
            .ToListAsync();

        var groups = await db.Groups.AsNoTracking()
            .Where(g => g.WorkspaceId == workspaceId && !g.IsArchived && g.Name.Contains(term))
            .OrderBy(g => g.Name).Take(PerKind)
            .Select(g => new { g.Id, g.Name })
            .ToListAsync();

        var lessons = await db.Lessons.AsNoTracking()
            .Where(l => l.WorkspaceId == workspaceId && !l.IsArchived && l.Title.Contains(term))
            .OrderBy(l => l.Title).Take(PerKind)
            .Select(l => new { l.Id, l.Title, GroupName = l.Group!.Name })
            .ToListAsync();

        return
        [
            .. students.Select(s => new SearchHit("user", s.FullName, "Student", $"/students/{s.Id}")),
            .. parents.Select(p => new SearchHit("user", p.FullName, "Parent", $"/parents/{p.Id}/edit")),
            .. assistants.Select(name => new SearchHit("user", name, "Assistant", "/staff")),
            .. groups.Select(g => new SearchHit("group", g.Name, null, $"/groups/{g.Id}")),
            .. lessons.Select(l => new SearchHit("lesson", l.Title, l.GroupName, $"/lessons/{l.Id}"))
        ];
    }

    // An organization's own teachers, assistants and groups. Assistants have
    // no page of their own; the People list needs that permission.
    private static async Task<List<SearchHit>> OrganizationAsync(
        ApplicationDbContext db, ClaimsPrincipal user, string term)
    {
        OrganizationScope scope;
        try { scope = await OrganizationAccess.ResolveAsync(db, user); }
        catch (OrganizationOperationException) { return []; }

        bool Matches(string? value) => value?.Contains(term, StringComparison.OrdinalIgnoreCase) == true;
        var teachers = await OrganizationAccess.TeachersAsync(db, scope.OrganizationId);

        List<string> assistants = [];
        if (scope.Allows(OrganizationPermission.People) || scope.Allows(OrganizationPermission.Money))
        {
            assistants = await db.OrganizationMembers.AsNoTracking()
                .Where(m => m.OrganizationId == scope.OrganizationId &&
                            m.Kind == OrganizationMemberKind.Assistant &&
                            (m.User.FullName.Contains(term) ||
                             (m.User.Email != null && m.User.Email.Contains(term))))
                .OrderBy(m => m.User.FullName).Take(PerKind)
                .Select(m => m.User.FullName)
                .ToListAsync();
        }

        var groups = await db.Groups.AsNoTracking()
            .Where(g => g.Workspace.OrganizationId == scope.OrganizationId && !g.IsArchived &&
                        g.Name.Contains(term))
            .OrderBy(g => g.Name).Take(PerKind)
            .Select(g => new { g.Name, g.OwnerUserId })
            .ToListAsync();

        return
        [
            .. teachers.Where(t => Matches(t.FullName) || Matches(t.Email)).Take(PerKind)
                .Select(t => new SearchHit("user", t.FullName, "Teacher", $"/organization/teachers/{t.UserId}")),
            .. assistants.Select(name => new SearchHit("user", name, "Assistant", "/organization/people")),
            .. groups.Select(g => new SearchHit("group", g.Name,
                teachers.FirstOrDefault(t => t.UserId == g.OwnerUserId)?.FullName,
                $"/organization/teachers/{g.OwnerUserId}"))
        ];
    }

    // An assistant sees only the groups they work in.
    private static async Task<List<SearchHit>> AssistantAsync(ApplicationDbContext db, string userId, string term)
    {
        var mine = db.GroupMembers
            .StillOpen()
            .Where(m => m.UserId == userId && m.Role == GroupRole.Assistant &&
                        m.Status == GroupMemberStatus.Active && !m.Group.IsArchived)
            .Select(m => m.GroupId);

        var students = await (
                from member in db.GroupMembers.AsNoTracking()
                join account in db.Users on member.UserId equals account.Id
                where mine.Contains(member.GroupId) && member.Role == GroupRole.Student &&
                      member.Status == GroupMemberStatus.Active && account.FullName.Contains(term)
                orderby account.FullName, member.GroupId
                select new { account.Id, account.FullName, member.GroupId, GroupName = member.Group.Name })
            .Take(PerKind * 4)
            .ToListAsync();

        var groups = await db.Groups.AsNoTracking()
            .Where(g => mine.Contains(g.Id) && g.Name.Contains(term))
            .OrderBy(g => g.Name).Take(PerKind)
            .Select(g => new { g.Id, g.Name })
            .ToListAsync();

        // The classroom of the group is where an assistant sees its lessons.
        var lessons = await db.Lessons.AsNoTracking()
            .Where(l => !l.IsArchived && l.GroupId != null && mine.Contains(l.GroupId.Value) &&
                        l.Title.Contains(term))
            .OrderBy(l => l.Title).Take(PerKind)
            .Select(l => new { l.Title, GroupId = l.GroupId!.Value, GroupName = l.Group!.Name })
            .ToListAsync();

        return
        [
            .. students.DistinctBy(s => s.Id).Take(PerKind)
                .Select(s => new SearchHit("user", s.FullName, s.GroupName, $"/groups/{s.GroupId}/members")),
            .. groups.Select(g => new SearchHit("group", g.Name, null, $"/groups/{g.Id}")),
            .. lessons.Select(l => new SearchHit("lesson", l.Title, l.GroupName, $"/groups/{l.GroupId}"))
        ];
    }

    // Students have no pages about other people, so only groups and lessons.
    private static async Task<List<SearchHit>> StudentAsync(ApplicationDbContext db, string userId, string term)
    {
        var memberships = db.GroupMembers.Where(m =>
            m.UserId == userId && m.Role == GroupRole.Student &&
            m.Status == GroupMemberStatus.Active && !m.Group.IsArchived);

        var groups = await memberships.AsNoTracking()
            .Where(m => m.Group.Name.Contains(term))
            .OrderBy(m => m.Group.Name).Take(PerKind)
            .Select(m => new { m.GroupId, m.Group.Name })
            .ToListAsync();

        // The rule of StudentAccess: a profile in the workspace, and paid up
        // in the lesson's group.
        var now = DateTime.UtcNow;
        var open = memberships
            .Where(m => m.PaidUntilUtc > now && m.Group.SuspendedAtUtc == null)
            .Select(m => m.GroupId);

        var lessons = await db.Lessons.AsNoTracking()
            .Where(l => !l.IsArchived && l.Title.Contains(term) &&
                        (l.GroupId == null || open.Contains(l.GroupId.Value)) &&
                        db.Students.Any(s => s.WorkspaceId == l.WorkspaceId && s.UserId == userId && !s.IsArchived))
            .OrderBy(l => l.Title).Take(PerKind)
            .Select(l => new { l.Id, l.Title, GroupName = l.Group!.Name })
            .ToListAsync();

        return
        [
            .. groups.Select(g => new SearchHit("group", g.Name, null, $"/groups/{g.GroupId}")),
            .. lessons.Select(l => new SearchHit("lesson", l.Title, l.GroupName, $"/student/lessons/{l.Id}"))
        ];
    }

    // A parent has no group or lesson pages: only their confirmed children.
    private static async Task<List<SearchHit>> ParentAsync(ApplicationDbContext db, string userId, string term)
    {
        var children = await db.Users.AsNoTracking()
            .Where(c => c.ParentUserId == userId && c.ParentLinkStatus == ParentLinks.Confirmed &&
                        c.FullName.Contains(term))
            .OrderBy(c => c.FullName).Take(PerKind)
            .Select(c => c.FullName)
            .ToListAsync();

        return [.. children.Select(name => new SearchHit("user", name, "Student", "/parent/dashboard"))];
    }
}
