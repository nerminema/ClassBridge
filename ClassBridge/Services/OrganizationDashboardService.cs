using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using ClassBridge.Data;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// How the organization's teachers and their groups are doing.
public sealed class OrganizationDashboardService(
    IDbContextFactory<ApplicationDbContext> contextFactory,
    AuthenticationStateProvider authentication) : IOrganizationDashboardGateway
{
    public async Task<OrganizationProgressView> GetAsync(string? subject = null, string? term = null)
    {
        var user = await UserAsync();
        await using var db = await contextFactory.CreateDbContextAsync();
        var scope = await OrganizationAccess.ResolveAsync(db, user);

        var teachers = await OrganizationAccess.TeachersAsync(db, scope.OrganizationId);
        var groups = await GroupsAsync(db, teachers);

        var subjects = Names(groups.Select(g => g.SubjectName));
        var terms = Names(groups.Select(g => g.TermName));

        subject = string.IsNullOrWhiteSpace(subject) ? null : subject;
        term = string.IsNullOrWhiteSpace(term) ? null : term;
        var filtered = groups
            .Where(g => Matches(g.SubjectName, subject) && Matches(g.TermName, term))
            .ToList();
        var marks = await MarksAsync(db, filtered);

        var progress = teachers
            .Select(t => Progress(t, filtered, marks))
            // A narrowed view lists only the teachers it has groups for.
            .Where(p => p.Groups.Count > 0 || (p.IsActive && subject is null && term is null))
            .ToList();

        var all = GroupMarks.Pool(filtered.Select(g => marks[g.Id]));
        return new OrganizationProgressView(subjects, terms, all.Students.Count, all.Summary(), progress);
    }

    public async Task<OrganizationTeacherProgress> GetTeacherAsync(string teacherUserId)
    {
        var user = await UserAsync();
        await using var db = await contextFactory.CreateDbContextAsync();
        var scope = await OrganizationAccess.ResolveAsync(db, user);
        var teacher = await OrganizationAccess.RequireTeacherAsync(db, scope, teacherUserId);

        var groups = await GroupsAsync(db, [teacher]);
        return Progress(teacher, groups, await MarksAsync(db, groups));
    }

    private sealed record GroupRow(
        int Id, string Name, int WorkspaceId, string? SubjectName, string? TermName, List<string> Assistants);

    // The teachers' open groups.
    private static async Task<List<GroupRow>> GroupsAsync(
        ApplicationDbContext db, IReadOnlyCollection<OrganizationTeacher> teachers)
    {
        var workspaceIds = teachers.Select(t => t.WorkspaceId).ToList();
        var rows = await db.Groups.AsNoTracking()
            .Where(g => workspaceIds.Contains(g.WorkspaceId) && !g.IsArchived)
            .OrderBy(g => g.Name)
            .Select(g => new
            {
                g.Id, g.Name, g.WorkspaceId,
                SubjectName = g.Subject != null ? g.Subject.Name : null,
                TermName = g.Term != null ? g.Term.Name : null
            })
            .ToListAsync();

        var groupIds = rows.Select(r => r.Id).ToList();
        var assistants = await db.GroupMembers.AsNoTracking()
            .Where(m => groupIds.Contains(m.GroupId) && m.Role == GroupRole.Assistant &&
                        m.Status == GroupMemberStatus.Active)
            .Select(m => new { m.GroupId, m.User.FullName, m.User.Email })
            .ToListAsync();

        return rows.Select(r => new GroupRow(
                r.Id, r.Name, r.WorkspaceId, r.SubjectName, r.TermName,
                assistants.Where(a => a.GroupId == r.Id)
                    .Select(a => string.IsNullOrWhiteSpace(a.FullName) ? a.Email ?? "" : a.FullName)
                    .OrderBy(n => n).ToList()))
            .ToList();
    }

    private static Task<Dictionary<int, GroupMarks>> MarksAsync(
        ApplicationDbContext db, List<GroupRow> groups) =>
        GroupMarks.LoadAsync(db, groups.Select(g => (g.Id, g.WorkspaceId)).ToList(), DateTime.UtcNow);

    private static OrganizationTeacherProgress Progress(
        OrganizationTeacher teacher, List<GroupRow> groups, Dictionary<int, GroupMarks> marks)
    {
        var mine = groups.Where(g => g.WorkspaceId == teacher.WorkspaceId).ToList();
        var all = GroupMarks.Pool(mine.Select(g => marks[g.Id]));

        return new OrganizationTeacherProgress(
            teacher.UserId, teacher.FullName, teacher.Email, teacher.IsActive,
            all.Students.Count, all.Summary(),
            mine.Select(g => new OrganizationGroupProgress(
                g.Id, g.Name, g.SubjectName, g.TermName,
                marks[g.Id].Students.Count, g.Assistants, marks[g.Id].Summary())).ToList());
    }

    // Each teacher names their own subjects and terms, so they are matched
    // by name, ignoring case.
    private static List<string> Names(IEnumerable<string?> names) =>
        names.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n).ToList();

    private static bool Matches(string? name, string? wanted) =>
        wanted is null || string.Equals(name, wanted, StringComparison.OrdinalIgnoreCase);

    private async Task<ClaimsPrincipal> UserAsync() =>
        (await authentication.GetAuthenticationStateAsync()).User;
}
