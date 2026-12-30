using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using ClassBridge.Data;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// A student points at a parent by phone number; the link stays Pending until
// that parent answers. This is where the parent is told and where they answer.
public sealed class ParentLinkRequestService(
    IDbContextFactory<ApplicationDbContext> contextFactory,
    NotificationService notifications,
    ILogger<ParentLinkRequestService> logger)
{
    // The one account a phone number means. A Parent account wins over a
    // teacher account on the same number; otherwise two matches are a guess.
    public static async Task<string?> FindAccountAsync(
        ApplicationDbContext db, string? phone, string? exceptUserId = null)
    {
        var key = MatchKey(phone);
        if (key.Length < 7) return null;

        var matches = await (
            from user in db.Users
            join link in db.UserRoles on user.Id equals link.UserId
            join role in db.Roles on link.RoleId equals role.Id
            where (role.Name == AppRoles.Parent || role.Name == AppRoles.Teacher)
                && user.Id != exceptUserId
                && user.PhoneNumber != null
                && user.PhoneNumber.Replace(" ", "").Replace("-", "").Replace("(", "")
                    .Replace(")", "").Replace("+", "").EndsWith(key)
            select new { user.Id, role.Name }).ToListAsync();

        var parents = matches.Where(m => m.Name == AppRoles.Parent).Select(m => m.Id).Distinct().ToList();
        if (parents.Count > 0) return parents.Count == 1 ? parents[0] : null;

        var others = matches.Select(m => m.Id).Distinct().ToList();
        return others.Count == 1 ? others[0] : null;
    }

    // The number to reach each student's parent: the confirmed parent account's,
    // otherwise the one the student gave. Keyed by student profile id.
    public static async Task<Dictionary<int, string>> ParentPhonesAsync(
        ApplicationDbContext db, IReadOnlyCollection<int> studentIds)
    {
        if (studentIds.Count == 0) return [];

        var rows = await (
            from student in db.Students
            join account in db.Users on student.UserId equals account.Id
            where studentIds.Contains(student.Id)
            select new
            {
                student.Id,
                Given = account.ParentPhoneNumber,
                Linked = db.Users
                    .Where(p => p.Id == account.ParentUserId &&
                                account.ParentLinkStatus == ParentLinks.Confirmed)
                    .Select(p => p.PhoneNumber)
                    .FirstOrDefault()
            }).ToListAsync();

        return rows.Select(r => new { r.Id, Phone = r.Linked ?? r.Given })
            .Where(r => !string.IsNullOrWhiteSpace(r.Phone))
            .ToDictionary(r => r.Id, r => r.Phone!);
    }

    // Call after a link has become Pending. Never fails the sign-up or save
    // that made the request: the request itself is already stored.
    public async Task NotifyAsync(string accountId, string studentName)
    {
        try
        {
            await using var db = await contextFactory.CreateDbContextAsync();
            var isParent = await (
                from link in db.UserRoles
                join role in db.Roles on link.RoleId equals role.Id
                where link.UserId == accountId && role.Name == AppRoles.Parent
                select link).AnyAsync();

            var name = string.IsNullOrWhiteSpace(studentName) ? "A student" : studentName.Trim();

            await notifications.CreateAsync(
                null, accountId, NotificationType.System,
                "Link request",
                $"{name} asks to link to your account. Accept or decline the request.",
                isParent ? "/parent/links" : "/account/profile");
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Could not send the link request notification.");
        }
    }

    public async Task<List<FamilyLinkRequest>> GetRequestsAsync(ClaimsPrincipal user)
    {
        var parentId = ParentId(user);
        await using var db = await contextFactory.CreateDbContextAsync();

        await PickUpUnmatchedAsync(db, parentId);

        var rows = await db.Users.AsNoTracking()
            .Where(u => u.ParentUserId == parentId && u.ParentLinkStatus == ParentLinks.Pending)
            .OrderBy(u => u.FullName)
            .Select(u => new { u.Id, u.FullName, u.CreatedAtUtc })
            .ToListAsync();

        return rows.Select(u => new FamilyLinkRequest(u.Id,
                string.IsNullOrWhiteSpace(u.FullName) ? "Student" : u.FullName.Trim(),
                DateTime.SpecifyKind(u.CreatedAtUtc, DateTimeKind.Utc)))
            .ToList();
    }

    // Returns false when there is no longer such a request for this parent.
    public async Task<bool> AnswerAsync(ClaimsPrincipal user, string studentUserId, bool accept)
    {
        var parentId = ParentId(user);
        await using var db = await contextFactory.CreateDbContextAsync();

        var student = await db.Users.SingleOrDefaultAsync(u => u.Id == studentUserId &&
            u.ParentUserId == parentId && u.ParentLinkStatus == ParentLinks.Pending);
        if (student is null) return false;

        student.ParentLinkStatus = accept ? ParentLinks.Confirmed : ParentLinks.Declined;
        if (!accept) student.ParentUserId = null;
        await db.SaveChangesAsync();
        return true;
    }

    // Students who typed this parent's number but were never matched to any
    // account (the number was shared, or the parent saved it later) become
    // normal requests here. Declined links stay declined.
    private async Task PickUpUnmatchedAsync(ApplicationDbContext db, string parentId)
    {
        var phone = await db.Users.Where(u => u.Id == parentId).Select(u => u.PhoneNumber).SingleOrDefaultAsync();
        var key = MatchKey(phone);
        if (key.Length < 7 || await FindAccountAsync(db, phone) != parentId) return;

        var students = await (
            from student in db.Users
            join link in db.UserRoles on student.Id equals link.UserId
            join role in db.Roles on link.RoleId equals role.Id
            where role.Name == AppRoles.Student
                && !student.IsDisabled
                && student.ParentUserId == null
                && student.ParentLinkStatus == ParentLinks.None
                && student.ParentPhoneNumber != null
                && student.ParentPhoneNumber.Replace(" ", "").Replace("-", "").Replace("(", "")
                    .Replace(")", "").Replace("+", "").EndsWith(key)
            select student).ToListAsync();
        if (students.Count == 0) return;

        foreach (var student in students)
        {
            student.ParentUserId = parentId;
            student.ParentLinkStatus = ParentLinks.Pending;
        }

        try
        {
            await db.SaveChangesAsync();
        }
        // Another tab got there first: it also sends the notification.
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return;
        }

        foreach (var student in students)
        {
            await NotifyAsync(parentId, student.FullName);
        }
    }

    private static string ParentId(ClaimsPrincipal user) =>
        user.IsInRole(AppRoles.Parent) && user.FindFirstValue(ClaimTypes.NameIdentifier) is { } id
            ? id
            : throw new UnauthorizedAccessException();

    // Digits only, last 10: so 01012345678 and +201012345678 match.
    private static string MatchKey(string? phone)
    {
        var digits = new string((phone ?? string.Empty).Where(char.IsDigit).ToArray());
        return digits.Length > 10 ? digits[^10..] : digits;
    }
}
