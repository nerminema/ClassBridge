using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

/// <summary>
/// Teacher-side parent management: the parents of a workspace, their accounts and
/// their links to students. A parent belongs to a workspace when they are a
/// workspace member (created or linked by the teacher) or when a student of the
/// workspace has pointed at them (pending or approved link).
/// The link itself lives on the student's account (ParentUserId + ParentLinkStatus).
/// </summary>
public sealed class ParentService(
    IDbContextFactory<ApplicationDbContext> contextFactory,
    UserManager<ApplicationUser> users,
    IPasswordResetEmailSender mail,
    ILogger<ParentService> logger)
{
    private const int PageSize = 20;

    // ---------------------------------------------------------------- parents

    public async Task<ParentListResponse> GetParentsAsync(ClaimsPrincipal user, string? search, int page = 1)
    {
        if (page < 1 || page > int.MaxValue / PageSize) throw Error(400, "The page number is invalid.");
        search = search?.Trim();
        if (search?.Length > 100) throw Error(400, "Search must be 100 characters or fewer.");

        await using var db = await contextFactory.CreateDbContextAsync();
        var (workspaceId, _) = await GetWorkspaceAsync(db, user);
        var query = ParentsInWorkspace(db, workspaceId, await ParentRoleIdAsync(db));

        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(u => u.FullName.Contains(search) ||
                                     (u.Email != null && u.Email.Contains(search)) ||
                                     (u.PhoneNumber != null && u.PhoneNumber.Contains(search)) ||
                                     // Also find a parent by the name or code of a linked child.
                                     db.Users.Any(c => c.ParentUserId == u.Id &&
                                         (c.ParentLinkStatus == ParentLinks.Pending || c.ParentLinkStatus == ParentLinks.Confirmed) &&
                                         db.Students.Any(s => s.WorkspaceId == workspaceId && s.UserId == c.Id &&
                                             (s.FullName.Contains(search) || s.StudentCode.Contains(search)))));

        int count = await query.CountAsync();
        var parents = await query.OrderBy(u => u.FullName).ThenBy(u => u.Id)
            .Skip((page - 1) * PageSize).Take(PageSize)
            .Select(u => new { u.Id, u.FullName, u.Email, u.PhoneNumber, HasPassword = u.PasswordHash != null })
            .ToListAsync();

        var children = await ChildrenOfAsync(db, workspaceId, parents.Select(p => p.Id).ToList());

        return new ParentListResponse
        {
            Items = parents.Select(p => new ParentListItem
            {
                UserId = p.Id, FullName = p.FullName, Email = p.Email, PhoneNumber = p.PhoneNumber,
                IsActivated = p.HasPassword,
                Children = children.TryGetValue(p.Id, out var list) ? list : []
            }).ToList(),
            TotalCount = count, Page = page, PageSize = PageSize
        };
    }

    public async Task<ParentDetailsResponse> GetParentAsync(ClaimsPrincipal user, string parentUserId)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        var (workspaceId, _) = await GetWorkspaceAsync(db, user);
        return await LoadDetailsAsync(db, workspaceId, parentUserId);
    }

    public async Task<CreateParentResponse> CreateParentAsync(ClaimsPrincipal user,
        CreateParentRequest request, string baseUri, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        var (workspaceId, teacherName) = await GetWorkspaceAsync(db, user);
        Normalize(request);

        if (await users.FindByEmailAsync(request.Email) is not null)
            throw Error(409, "An account already uses this email address. If it belongs to this parent, " +
                             "they appear here as soon as one of your students enters their phone number, " +
                             "or you can ask the parent for the email they registered with.");

        await CheckPhoneFreeAsync(db, request.PhoneNumber, exceptUserId: null);

        // Check the optional child before anything is created.
        ApplicationUser? childAccount = null;
        if (request.StudentId is int studentId)
        {
            childAccount = await FindStudentAccountAsync(db, workspaceId, studentId);
            if (childAccount.ParentLinkStatus == ParentLinks.Confirmed && childAccount.ParentUserId is not null)
                throw Error(409, "That student already has an approved parent. Revoke it on the Parent links page first.");
        }

        var parent = new ApplicationUser
        {
            UserName = request.Email,
            Email = request.Email,
            FullName = request.FullName,
            PhoneNumber = request.PhoneNumber,
            RequestedRole = AppRoles.Parent,
            RegistrationStatus = 1,
            CreatedAtUtc = DateTime.UtcNow
        };

        // No password: the parent chooses one from the invitation email.
        var created = await users.CreateAsync(parent);
        if (!created.Succeeded) throw Error(400, string.Join(" ", created.Errors.Select(e => e.Description)));

        var role = await users.AddToRoleAsync(parent, AppRoles.Parent);
        if (!role.Succeeded)
        {
            await users.DeleteAsync(parent);
            throw Error(400, string.Join(" ", role.Errors.Select(e => e.Description)));
        }

        await EnsureWorkspaceMemberAsync(db, workspaceId, parent.Id);

        if (childAccount is not null)
        {
            var tracked = await db.Users.SingleAsync(u => u.Id == childAccount.Id);
            tracked.ParentUserId = parent.Id;
            tracked.ParentLinkStatus = ParentLinks.Confirmed;
        }

        await db.SaveChangesAsync(cancellationToken);

        bool sent = await TrySendInvitationAsync(parent, teacherName, baseUri, cancellationToken);

        return new CreateParentResponse
        {
            Parent = await LoadDetailsAsync(db, workspaceId, parent.Id),
            InvitationSent = sent
        };
    }

    public async Task<ParentDetailsResponse> UpdateParentAsync(ClaimsPrincipal user,
        string parentUserId, SaveParentRequest request)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        var (workspaceId, _) = await GetWorkspaceAsync(db, user);
        await EnsureInWorkspaceAsync(db, workspaceId, parentUserId);
        Normalize(request);

        var parent = await users.FindByIdAsync(parentUserId) ?? throw NotFound();

        if (!string.Equals(parent.Email, request.Email, StringComparison.OrdinalIgnoreCase))
        {
            // Once the parent has signed in, only they may change their login email;
            // otherwise an email change plus a reset link would hand over the account.
            if (parent.PasswordHash is not null)
                throw Error(400, "This parent has already activated the account, so only they can change the email address.");

            var other = await users.FindByEmailAsync(request.Email);
            if (other is not null && other.Id != parent.Id)
                throw Error(409, "Another account already uses this email address.");

            parent.Email = request.Email;
            parent.UserName = request.Email;
        }

        await CheckPhoneFreeAsync(db, request.PhoneNumber, parent.Id);

        parent.FullName = request.FullName;
        parent.PhoneNumber = request.PhoneNumber;

        var result = await users.UpdateAsync(parent);
        if (!result.Succeeded) throw Error(400, string.Join(" ", result.Errors.Select(e => e.Description)));

        return await LoadDetailsAsync(db, workspaceId, parentUserId);
    }

    public async Task<ResendInvitationResponse> ResendInvitationAsync(ClaimsPrincipal user,
        string parentUserId, string baseUri, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        var (workspaceId, teacherName) = await GetWorkspaceAsync(db, user);
        await EnsureInWorkspaceAsync(db, workspaceId, parentUserId);

        var parent = await users.FindByIdAsync(parentUserId) ?? throw NotFound();
        if (parent.PasswordHash is not null)
            throw Error(409, "This parent has already activated the account. They can use “Forgot password?” on the sign-in page.");

        return new ResendInvitationResponse
        {
            InvitationSent = await TrySendInvitationAsync(parent, teacherName, baseUri, cancellationToken)
        };
    }

    // A parent signing up whose account a teacher already created: the link to
    // choose a password goes to that account's own email address, never to the
    // browser, because knowing phone numbers does not prove who is asking.
    public Task<bool> SendActivationLinkAsync(ApplicationUser parent, string baseUri,
        CancellationToken cancellationToken = default) =>
        TrySendInvitationAsync(parent, teacherName: null, baseUri, cancellationToken);

    // ------------------------------------------------------------------ links

    public async Task<ParentLinkListResponse> GetLinksAsync(ClaimsPrincipal user, string? filter)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        var (workspaceId, _) = await GetWorkspaceAsync(db, user);

        var rows = await (
            from s in db.Students.AsNoTracking()
            where s.WorkspaceId == workspaceId && !s.IsArchived && s.UserId != null
            join a in db.Users.AsNoTracking() on s.UserId equals a.Id
            join p in db.Users.AsNoTracking() on a.ParentUserId equals p.Id into parents
            from p in parents.DefaultIfEmpty()
            orderby s.FullName, s.Id
            select new ParentLinkItem
            {
                StudentId = s.Id, StudentCode = s.StudentCode, StudentName = s.FullName,
                ParentPhoneOnProfile = a.ParentPhoneNumber,
                Status = a.ParentLinkStatus,
                ParentUserId = p != null ? p.Id : null,
                ParentName = p != null ? p.FullName : null,
                ParentEmail = p != null ? p.Email : null,
                ParentPhoneNumber = p != null ? p.PhoneNumber : null
            }).ToListAsync();

        // A link only counts when it still points at an existing account.
        foreach (var row in rows.Where(r => r.ParentUserId is null && r.Status is ParentLinks.Pending or ParentLinks.Confirmed))
            row.Status = ParentLinks.None;

        var response = new ParentLinkListResponse
        {
            PendingCount = rows.Count(r => r.Status == ParentLinks.Pending),
            ApprovedCount = rows.Count(r => r.Status == ParentLinks.Confirmed),
            UnlinkedCount = rows.Count(r => r.Status is ParentLinks.None or ParentLinks.Declined)
        };

        response.Items = (filter?.Trim().ToLowerInvariant()) switch
        {
            "pending" => rows.Where(r => r.Status == ParentLinks.Pending).ToList(),
            "approved" => rows.Where(r => r.Status == ParentLinks.Confirmed).ToList(),
            "unlinked" => rows.Where(r => r.Status is ParentLinks.None or ParentLinks.Declined).ToList(),
            _ => rows
        };

        return response;
    }

    public async Task<ParentLinkOptionsResponse> GetLinkOptionsAsync(ClaimsPrincipal user)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        var (workspaceId, _) = await GetWorkspaceAsync(db, user);

        var parents = await ParentsInWorkspace(db, workspaceId, await ParentRoleIdAsync(db))
            .OrderBy(u => u.FullName)
            .Select(u => new ParentOption { UserId = u.Id, FullName = u.FullName, Email = u.Email })
            .ToListAsync();

        var students = await (
            from s in db.Students.AsNoTracking()
            where s.WorkspaceId == workspaceId && !s.IsArchived && s.UserId != null
            join a in db.Users.AsNoTracking() on s.UserId equals a.Id
            orderby s.FullName
            select new StudentAccountOption
            {
                StudentId = s.Id, StudentCode = s.StudentCode, FullName = s.FullName,
                HasApprovedParent = a.ParentLinkStatus == ParentLinks.Confirmed && a.ParentUserId != null
            }).ToListAsync();

        return new ParentLinkOptionsResponse { Parents = parents, Students = students };
    }

    public async Task ApproveLinkAsync(ClaimsPrincipal user, int studentId)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        var (workspaceId, _) = await GetWorkspaceAsync(db, user);
        var account = await FindStudentAccountAsync(db, workspaceId, studentId, track: true);

        if (account.ParentLinkStatus != ParentLinks.Pending || account.ParentUserId is null ||
            !await db.Users.AnyAsync(u => u.Id == account.ParentUserId))
            throw Error(409, "There is no request waiting for approval for this student. Reload the list.");

        account.ParentLinkStatus = ParentLinks.Confirmed;
        await EnsureWorkspaceMemberAsync(db, workspaceId, account.ParentUserId);
        WorkspaceAudit.Add(db, workspaceId, user, "parent-link.approve", "Student",
            studentId.ToString(System.Globalization.CultureInfo.InvariantCulture), account.FullName,
            "Parent " + await ParentNameAsync(db, account.ParentUserId));
        await db.SaveChangesAsync();
    }

    private static async Task<string?> ParentNameAsync(ApplicationDbContext db, string? parentUserId) =>
        await db.Users.AsNoTracking().Where(u => u.Id == parentUserId)
            .Select(u => string.IsNullOrEmpty(u.FullName) ? u.Email : u.FullName)
            .FirstOrDefaultAsync();

    public async Task RevokeLinkAsync(ClaimsPrincipal user, int studentId)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        var (workspaceId, _) = await GetWorkspaceAsync(db, user);
        var account = await FindStudentAccountAsync(db, workspaceId, studentId, track: true);

        if (account.ParentLinkStatus is not (ParentLinks.Pending or ParentLinks.Confirmed))
            throw Error(409, "This student has no parent link to revoke. Reload the list.");

        // Declined stops the automatic phone matching from linking the same parent again
        // until the student enters a different parent phone number.
        var parentName = await ParentNameAsync(db, account.ParentUserId);
        var wasPending = account.ParentLinkStatus == ParentLinks.Pending;
        account.ParentUserId = null;
        account.ParentLinkStatus = ParentLinks.Declined;
        WorkspaceAudit.Add(db, workspaceId, user, wasPending ? "parent-link.decline" : "parent-link.revoke",
            "Student", studentId.ToString(System.Globalization.CultureInfo.InvariantCulture), account.FullName,
            "Parent " + parentName);
        await db.SaveChangesAsync();
    }

    public async Task CreateLinkAsync(ClaimsPrincipal user, CreateParentLinkRequest request)
    {
        Validate(request);
        await using var db = await contextFactory.CreateDbContextAsync();
        var (workspaceId, _) = await GetWorkspaceAsync(db, user);
        await EnsureInWorkspaceAsync(db, workspaceId, request.ParentUserId);
        var account = await FindStudentAccountAsync(db, workspaceId, request.StudentId, track: true);

        if (account.ParentLinkStatus == ParentLinks.Confirmed && account.ParentUserId is not null)
            throw Error(409, account.ParentUserId == request.ParentUserId
                ? "This parent is already linked to that student."
                : "That student already has an approved parent. Revoke it first.");

        account.ParentUserId = request.ParentUserId;
        account.ParentLinkStatus = ParentLinks.Confirmed;
        await EnsureWorkspaceMemberAsync(db, workspaceId, request.ParentUserId);
        WorkspaceAudit.Add(db, workspaceId, user, "parent-link.create", "Student",
            request.StudentId.ToString(System.Globalization.CultureInfo.InvariantCulture), account.FullName,
            "Parent " + await ParentNameAsync(db, request.ParentUserId));
        await db.SaveChangesAsync();
    }

    // ---------------------------------------------------------------- helpers

    private static IQueryable<ApplicationUser> ParentsInWorkspace(ApplicationDbContext db, int workspaceId, string parentRoleId) =>
        db.Users.AsNoTracking().Where(u =>
            db.UserRoles.Any(r => r.UserId == u.Id && r.RoleId == parentRoleId) &&
            (db.WorkspaceMembers.Any(m => m.WorkspaceId == workspaceId && m.UserId == u.Id && m.IsActive) ||
             db.Users.Any(c => c.ParentUserId == u.Id &&
                 (c.ParentLinkStatus == ParentLinks.Pending || c.ParentLinkStatus == ParentLinks.Confirmed) &&
                 db.Students.Any(s => s.WorkspaceId == workspaceId && s.UserId == c.Id))));

    private static async Task<string> ParentRoleIdAsync(ApplicationDbContext db) =>
        await db.Roles.Where(r => r.Name == AppRoles.Parent).Select(r => r.Id).SingleOrDefaultAsync()
        ?? throw Error(500, "The Parent role is missing.");

    private static async Task EnsureInWorkspaceAsync(ApplicationDbContext db, int workspaceId, string parentUserId)
    {
        if (string.IsNullOrWhiteSpace(parentUserId) ||
            !await ParentsInWorkspace(db, workspaceId, await ParentRoleIdAsync(db)).AnyAsync(u => u.Id == parentUserId))
            throw NotFound();
    }

    private static async Task<ParentDetailsResponse> LoadDetailsAsync(ApplicationDbContext db, int workspaceId, string parentUserId)
    {
        await EnsureInWorkspaceAsync(db, workspaceId, parentUserId);
        var p = await db.Users.AsNoTracking().SingleAsync(u => u.Id == parentUserId);
        var children = await ChildrenOfAsync(db, workspaceId, [p.Id]);
        return new ParentDetailsResponse
        {
            UserId = p.Id, FullName = p.FullName, Email = p.Email, PhoneNumber = p.PhoneNumber,
            IsActivated = p.PasswordHash is not null,
            CanChangeEmail = p.PasswordHash is null,
            CreatedAtUtc = DateTime.SpecifyKind(p.CreatedAtUtc, DateTimeKind.Utc),
            Children = children.TryGetValue(p.Id, out var list) ? list : []
        };
    }

    // Pending and approved children of the given parents, limited to this workspace.
    private static async Task<Dictionary<string, List<ParentChildSummary>>> ChildrenOfAsync(
        ApplicationDbContext db, int workspaceId, List<string> parentIds)
    {
        if (parentIds.Count == 0) return [];

        var rows = await (
            from s in db.Students.AsNoTracking()
            where s.WorkspaceId == workspaceId && s.UserId != null
            join a in db.Users.AsNoTracking() on s.UserId equals a.Id
            where a.ParentUserId != null && parentIds.Contains(a.ParentUserId) &&
                  (a.ParentLinkStatus == ParentLinks.Pending || a.ParentLinkStatus == ParentLinks.Confirmed)
            orderby s.FullName
            select new
            {
                ParentId = a.ParentUserId!,
                Child = new ParentChildSummary
                {
                    StudentId = s.Id, StudentCode = s.StudentCode, FullName = s.FullName,
                    LinkStatus = a.ParentLinkStatus
                }
            }).ToListAsync();

        return rows.GroupBy(r => r.ParentId).ToDictionary(g => g.Key, g => g.Select(r => r.Child).ToList());
    }

    private static async Task<ApplicationUser> FindStudentAccountAsync(ApplicationDbContext db, int workspaceId,
        int studentId, bool track = false)
    {
        var userId = await db.Students.AsNoTracking()
            .Where(s => s.WorkspaceId == workspaceId && s.Id == studentId && !s.IsArchived)
            .Select(s => new { s.UserId })
            .SingleOrDefaultAsync() ?? throw Error(404, "The student could not be found in your workspace.");

        if (userId.UserId is null)
            throw Error(400, "This student has no login account yet, so a parent cannot be linked.");

        var query = track ? db.Users : db.Users.AsNoTracking();
        return await query.SingleOrDefaultAsync(u => u.Id == userId.UserId)
               ?? throw Error(404, "The student's account could not be found.");
    }

    private static async Task EnsureWorkspaceMemberAsync(ApplicationDbContext db, int workspaceId, string userId)
    {
        var membership = await db.WorkspaceMembers
            .SingleOrDefaultAsync(m => m.WorkspaceId == workspaceId && m.UserId == userId);
        if (membership is null)
            db.WorkspaceMembers.Add(new WorkspaceMember
            {
                WorkspaceId = workspaceId, UserId = userId, IsActive = true, JoinedAtUtc = DateTime.UtcNow
            });
        else
            membership.IsActive = true;
    }

    // Students are matched to parents by phone number, so two parent or teacher
    // accounts with the same number would stop that matching from working.
    private static async Task CheckPhoneFreeAsync(ApplicationDbContext db, string phone, string? exceptUserId)
    {
        var key = PhoneKey(phone);
        if (key.Length < 7) throw Error(400, "Enter a full phone number.");

        var roleIds = await db.Roles.Where(r => r.Name == AppRoles.Parent || r.Name == AppRoles.Teacher)
            .Select(r => r.Id).ToListAsync();

        bool taken = await db.Users.AnyAsync(u => u.Id != exceptUserId && u.PhoneNumber != null &&
            u.PhoneNumber.Replace(" ", "").Replace("-", "").Replace("(", "").Replace(")", "").Replace("+", "")
                .EndsWith(key) &&
            db.UserRoles.Any(r => r.UserId == u.Id && roleIds.Contains(r.RoleId)));

        if (taken) throw Error(409, "Another parent or teacher account already uses this phone number.");
    }

    private static string PhoneKey(string phone)
    {
        var digits = new string(phone.Where(char.IsDigit).ToArray());
        return digits.Length > 10 ? digits[^10..] : digits;
    }

    private async Task<bool> TrySendInvitationAsync(ApplicationUser parent, string? teacherName,
        string baseUri, CancellationToken cancellationToken)
    {
        try
        {
            var token = await users.GeneratePasswordResetTokenAsync(parent);
            var code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
            var link = $"{baseUri.TrimEnd('/')}/account/reset-password" +
                       $"?email={Uri.EscapeDataString(parent.Email!)}&code={code}";

            await mail.SendInvitationAsync(parent.Email!, parent.FullName, teacherName, link, cancellationToken);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Sending the parent invitation email failed.");
            return false;
        }
    }

    private static void Normalize(SaveParentRequest request)
    {
        request.FullName = (request.FullName ?? string.Empty).Trim();
        request.Email = (request.Email ?? string.Empty).Trim();
        request.PhoneNumber = (request.PhoneNumber ?? string.Empty).Trim();
        Validate(request);
    }

    private static void Validate(object request)
    {
        var results = new List<ValidationResult>();
        if (!Validator.TryValidateObject(request, new ValidationContext(request), results, true))
            throw Error(400, string.Join(" ", results.Select(r => r.ErrorMessage)));
    }

    private static async Task<(int WorkspaceId, string? TeacherName)> GetWorkspaceAsync(ApplicationDbContext db, ClaimsPrincipal user)
    {
        string? userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (user.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(userId))
            throw Error(401, "Your session has expired. Please sign in again.");
        if (!user.IsInRole(AppRoles.Teacher)) throw Error(403, "Only teachers can manage parents.");

        var workspace = await db.Workspaces.AsNoTracking()
            .Where(w => w.IsActive && w.OwnerUserId == userId &&
                        w.Members.Any(m => m.UserId == userId && m.IsActive))
            .OrderBy(w => w.Id)
            .Select(w => new { w.Id })
            .FirstOrDefaultAsync() ?? throw Error(403, "An active teacher workspace is required.");

        var teacherName = await db.Users.Where(u => u.Id == userId).Select(u => u.FullName).SingleOrDefaultAsync();
        return (workspace.Id, teacherName);
    }

    private static ParentOperationException Error(int status, string message) => new(status, message);
    private static ParentOperationException NotFound() => Error(404, "The parent could not be found in your workspace.");
}
