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

// An organization's announcements. CanReadQueryAsync is the one rule for who
// reads what; RecipientsAsync, for the notices, is its mirror.
public sealed class OrganizationAnnouncementService(
    IDbContextFactory<ApplicationDbContext> contextFactory,
    AuthenticationStateProvider authentication) : IOrganizationAnnouncementGateway
{
    private const int Listed = 100;

    // Every published announcement this account may read.
    public static async Task<IQueryable<OrganizationAnnouncement>> CanReadQueryAsync(
        ApplicationDbContext db, string userId)
    {
        var all = db.OrganizationAnnouncements.AsNoTracking()
            .Where(a => a.ArchivedAtUtc == null && a.Organization.IsActive);

        var member = await db.OrganizationMembers.AsNoTracking()
            .Where(m => m.UserId == userId && m.IsActive)
            .Select(m => new { m.OrganizationId, m.Kind, m.CanSendAnnouncements })
            .FirstOrDefaultAsync();

        if (member is not null)
        {
            var organizationId = member.OrganizationId;
            var own = all.Where(a => a.OrganizationId == organizationId);

            switch (member.Kind)
            {
                case OrganizationMemberKind.Owner:
                    return own;

                case OrganizationMemberKind.Manager:
                    return member.CanSendAnnouncements
                        ? own
                        : own.Where(a => a.TargetTeacherUserId == null && a.TargetGroupId == null);

                case OrganizationMemberKind.Teacher:
                    return own.Where(a =>
                        (a.TargetTeacherUserId == null && a.TargetGroupId == null) ||
                        a.TargetTeacherUserId == userId ||
                        (a.TargetGroup != null && a.TargetGroup.OwnerUserId == userId));

                default:
                    var assisted = db.GroupMembers.Where(g =>
                        g.UserId == userId && g.Role == GroupRole.Assistant &&
                        g.Status == GroupMemberStatus.Active && !g.Group.IsArchived);
                    return own.Where(a =>
                        (a.TargetTeacherUserId == null && a.TargetGroupId == null) ||
                        assisted.Any(g => g.Group.OwnerUserId == a.TargetTeacherUserId) ||
                        assisted.Any(g => g.GroupId == a.TargetGroupId));
            }
        }

        return FamilyReadQuery(db, userId);
    }

    // For accounts outside any organization: students read what is for their
    // groups, and parents what is for their confirmed children's groups.
    public static IQueryable<OrganizationAnnouncement> FamilyReadQuery(ApplicationDbContext db, string userId)
    {
        var all = db.OrganizationAnnouncements.AsNoTracking()
            .Where(a => a.ArchivedAtUtc == null && a.Organization.IsActive);
        var children = db.Users
            .Where(u => u.ParentUserId == userId && u.ParentLinkStatus == ParentLinks.Confirmed && !u.IsDisabled)
            .Select(u => u.Id);
        var seats = db.GroupMembers.Where(g =>
            (g.UserId == userId || children.Contains(g.UserId)) && g.Role == GroupRole.Student &&
            g.Status == GroupMemberStatus.Active && !g.Group.IsArchived);

        return all.Where(a => a.IncludeFamilies && seats.Any(g =>
            g.Group.Workspace.OrganizationId == a.OrganizationId &&
            (a.TargetGroupId == null || g.GroupId == a.TargetGroupId) &&
            (a.TargetTeacherUserId == null || g.Group.OwnerUserId == a.TargetTeacherUserId)));
    }

    // Who is told about an announcement: the people it is addressed to.
    public static async Task<List<string>> RecipientsAsync(ApplicationDbContext db, OrganizationAnnouncement a)
    {
        var members = db.OrganizationMembers.AsNoTracking()
            .Where(m => m.OrganizationId == a.OrganizationId && m.IsActive);

        var seats = db.GroupMembers.AsNoTracking()
            .Where(g => g.Status == GroupMemberStatus.Active && !g.Group.IsArchived &&
                        g.Group.Workspace.OrganizationId == a.OrganizationId &&
                        (a.TargetGroupId == null || g.GroupId == a.TargetGroupId) &&
                        (a.TargetTeacherUserId == null || g.Group.OwnerUserId == a.TargetTeacherUserId));

        List<string> staff;
        if (a.TargetGroupId == null && a.TargetTeacherUserId == null)
        {
            staff = await members.Select(m => m.UserId).ToListAsync();
        }
        else
        {
            var teacherId = a.TargetTeacherUserId ??
                            await db.Groups.Where(g => g.Id == a.TargetGroupId)
                                .Select(g => g.OwnerUserId).FirstOrDefaultAsync();
            var assistants = seats.Where(g => g.Role == GroupRole.Assistant).Select(g => g.UserId);
            staff = await members
                .Where(m => (m.Kind == OrganizationMemberKind.Teacher && m.UserId == teacherId) ||
                            (m.Kind == OrganizationMemberKind.Assistant && assistants.Contains(m.UserId)))
                .Select(m => m.UserId)
                .ToListAsync();
        }

        if (a.IncludeFamilies)
        {
            var students = await seats
                .Where(g => g.Role == GroupRole.Student && !g.User.IsDisabled)
                .Select(g => g.UserId)
                .Distinct()
                .ToListAsync();
            var parents = await db.Users.AsNoTracking()
                .Where(u => students.Contains(u.Id) && u.ParentUserId != null &&
                            u.ParentLinkStatus == ParentLinks.Confirmed)
                .Select(u => u.ParentUserId!)
                .Distinct()
                .ToListAsync();
            staff = [.. staff, .. students, .. parents];
        }

        return staff.Where(id => id != a.CreatedByUserId).Distinct().ToList();
    }

    public async Task<OrganizationNoticeBoard> GetBoardAsync()
    {
        var user = await UserAsync();
        await using var db = await contextFactory.CreateDbContextAsync();
        var scope = await OrganizationAccess.ResolveAsync(db, user, OrganizationPermission.Announcements);
        var teachers = await OrganizationAccess.TeachersAsync(db, scope.OrganizationId);
        var workspaceIds = teachers.Select(t => t.WorkspaceId).ToList();

        var groups = await db.Groups.AsNoTracking()
            .Where(g => workspaceIds.Contains(g.WorkspaceId) && !g.IsArchived)
            .OrderBy(g => g.Name)
            .Select(g => new { g.Id, g.Name, g.OwnerUserId })
            .ToListAsync();

        var targets = teachers.Where(t => t.IsActive)
            .Select(t => new NoticeTargetTeacher(t.UserId, t.FullName,
                groups.Where(g => g.OwnerUserId == t.UserId)
                    .Select(g => new NoticeTargetGroup(g.Id, g.Name)).ToList()))
            .ToList();

        var notices = await ViewsAsync(db, db.OrganizationAnnouncements.AsNoTracking()
            .Where(a => a.OrganizationId == scope.OrganizationId));

        return new OrganizationNoticeBoard(scope.OrganizationName, targets, notices);
    }

    public async Task PublishAsync(NewOrganizationNotice request)
    {
        var user = await UserAsync();
        request.Title = (request.Title ?? "").Trim();
        request.Body = (request.Body ?? "").Trim();

        var problems = new List<ValidationResult>();
        if (!Validator.TryValidateObject(request, new ValidationContext(request), problems, validateAllProperties: true))
            throw Error(400, string.Join(" ", problems.Select(p => p.ErrorMessage)));

        await using var db = await contextFactory.CreateDbContextAsync();
        var scope = await OrganizationAccess.ResolveAsync(db, user, OrganizationPermission.Announcements);

        string? teacherId = null;
        int? groupId = null;
        var audience = "Whole organization";

        if (request.GroupId is { } wanted)
        {
            var group = await OrganizationAccess.RequireGroupAsync(db, scope, wanted);
            if (group.IsArchived) throw Error(409, "That group is archived.");
            groupId = group.Id;
            audience = group.Name;
        }
        else if (!string.IsNullOrWhiteSpace(request.TeacherUserId))
        {
            var teacher = await OrganizationAccess.RequireTeacherAsync(db, scope, request.TeacherUserId);
            teacherId = teacher.UserId;
            audience = teacher.FullName;
        }

        var row = new OrganizationAnnouncement
        {
            OrganizationId = scope.OrganizationId,
            TargetTeacherUserId = teacherId,
            TargetGroupId = groupId,
            IncludeFamilies = request.IncludeFamilies,
            Title = request.Title,
            Body = request.Body,
            CreatedByUserId = scope.UserId,
            PublishedAtUtc = DateTime.UtcNow
        };
        db.OrganizationAnnouncements.Add(row);
        await db.SaveChangesAsync();

        OrganizationAudit.Add(db, scope.OrganizationId, user, "announcement.publish", "Announcement",
            row.Id.ToString(CultureInfo.InvariantCulture), row.Title, audience);
        await db.SaveChangesAsync();
    }

    public async Task SetArchivedAsync(int id, bool archived)
    {
        var user = await UserAsync();
        await using var db = await contextFactory.CreateDbContextAsync();
        var scope = await OrganizationAccess.ResolveAsync(db, user, OrganizationPermission.Announcements);

        var row = await db.OrganizationAnnouncements
            .FirstOrDefaultAsync(a => a.Id == id && a.OrganizationId == scope.OrganizationId)
            ?? throw Error(404, "That announcement was not found in your organization.");
        if ((row.ArchivedAtUtc is not null) == archived) return;

        row.ArchivedAtUtc = archived ? DateTime.UtcNow : null;
        OrganizationAudit.Add(db, scope.OrganizationId, user,
            archived ? "announcement.archive" : "announcement.restore", "Announcement",
            row.Id.ToString(CultureInfo.InvariantCulture), row.Title);
        await db.SaveChangesAsync();
    }

    public async Task<List<OrganizationNotice>> GetMyNoticesAsync()
    {
        var userId = UserId(await UserAsync());
        await using var db = await contextFactory.CreateDbContextAsync();
        return await ViewsAsync(db, await CanReadQueryAsync(db, userId));
    }

    public async Task<OrganizationNotice?> GetNoticeAsync(int id)
    {
        var userId = UserId(await UserAsync());
        await using var db = await contextFactory.CreateDbContextAsync();
        var readable = await CanReadQueryAsync(db, userId);
        return (await ViewsAsync(db, readable.Where(a => a.Id == id))).FirstOrDefault();
    }

    // ------------------------------------------------------------ plumbing

    private static async Task<List<OrganizationNotice>> ViewsAsync(
        ApplicationDbContext db, IQueryable<OrganizationAnnouncement> source)
    {
        var rows = await source
            .OrderByDescending(a => a.PublishedAtUtc)
            .Take(Listed)
            .Select(a => new
            {
                a.Id, a.Title, a.Body, a.IncludeFamilies, a.PublishedAtUtc, a.ArchivedAtUtc,
                Organization = a.Organization.Name,
                GroupName = a.TargetGroup != null ? a.TargetGroup.Name : null,
                TeacherName = db.Users
                    .Where(u => u.Id == (a.TargetGroup != null ? a.TargetGroup.OwnerUserId : a.TargetTeacherUserId))
                    .Select(u => u.FullName).FirstOrDefault(),
                CreatedBy = db.Users.Where(u => u.Id == a.CreatedByUserId)
                    .Select(u => u.FullName).FirstOrDefault()
            })
            .ToListAsync();

        return rows.Select(r => new OrganizationNotice(r.Id, r.Title, r.Body, r.Organization,
            r.TeacherName, r.GroupName, r.IncludeFamilies, r.CreatedBy ?? "", Utc(r.PublishedAtUtc),
            r.ArchivedAtUtc is { } archived ? Utc(archived) : null)).ToList();
    }

    private static string UserId(ClaimsPrincipal user)
    {
        var id = user.FindFirstValue(ClaimTypes.NameIdentifier);
        return user.Identity?.IsAuthenticated == true && !string.IsNullOrWhiteSpace(id)
            ? id
            : throw Error(401, "Your session has expired. Please sign in again.");
    }

    private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private async Task<ClaimsPrincipal> UserAsync() =>
        (await authentication.GetAuthenticationStateAsync()).User;

    private static OrganizationOperationException Error(int status, string message) => new(status, message);
}
