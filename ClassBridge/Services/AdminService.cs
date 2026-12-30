using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using System.Text;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

/// <summary>
/// The platform admin panel: every user, group and payment across all workspaces.
/// Every change is written to the admin audit log.
/// </summary>
public sealed class AdminService(
    IDbContextFactory<ApplicationDbContext> contextFactory,
    UserManager<ApplicationUser> users,
    IPasswordResetEmailSender mail,
    IDataProtectionProvider dataProtection,
    ClassBridge.Services.Ai.AiKeyStore aiKeys,
    ClassBridge.Services.Ai.OpenRouterClient ai,
    ILogger<AdminService> logger)
{
    private const int UserPageSize = 25;
    private const int GroupPageSize = 25;
    private const int PaymentPageSize = 50;
    private const int AuditPageSize = 50;
    public const int CsvMaxRows = 20000;

    public static readonly IReadOnlyList<(string Id, string Label)> PaymentMethods =
    [
        ("instapay", "InstaPay"),
        ("fawry", "Fawry"),
        ("wallet", "Mobile wallet"),
        ("card", "Card")
    ];

    private IDataProtector Protector => dataProtection.CreateProtector("ClassBridge.ProviderKeys");

    // ================================================================ overview

    public async Task<AdminOverview> GetOverviewAsync(ClaimsPrincipal admin)
    {
        RequireAdmin(admin);
        await using var db = await contextFactory.CreateDbContextAsync();

        var now = DateTime.UtcNow;
        var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var roleCounts = await (
            from ur in db.UserRoles
            join r in db.Roles on ur.RoleId equals r.Id
            group ur by r.Name into g
            select new { Role = g.Key, Count = g.Count() }).ToListAsync();
        int Count(string role) => roleCounts.FirstOrDefault(r => r.Role == role)?.Count ?? 0;

        var monthPaid = db.GroupPayments.AsNoTracking()
            .Where(p => p.Status == GroupPaymentStatus.Paid && p.PaidAtUtc >= monthStart);

        var overview = new AdminOverview
        {
            Teachers = Count(AppRoles.Teacher),
            Assistants = Count(AppRoles.Assistant),
            Students = Count(AppRoles.Student),
            Parents = Count(AppRoles.Parent),
            Admins = Count(AppRoles.Admin),
            DisabledUsers = await db.Users.CountAsync(u => u.IsDisabled),
            NewUsersLast30Days = await db.Users.CountAsync(u => u.CreatedAtUtc >= now.AddDays(-30)),
            Groups = await db.Groups.CountAsync(),
            SuspendedGroups = await db.Groups.CountAsync(g => g.SuspendedAtUtc != null),
            ArchivedGroups = await db.Groups.CountAsync(g => g.IsArchived),
            VolumeThisMonthEgp = await monthPaid.SumAsync(p => (decimal?)p.AmountEgp) ?? 0m,
            FeesThisMonthEgp = await monthPaid.SumAsync(p => (decimal?)p.PlatformFeeEgp) ?? 0m,
            PaymentsThisMonth = await monthPaid.CountAsync(),
            FailedPaymentsThisMonth = await db.GroupPayments.CountAsync(p =>
                p.Status == GroupPaymentStatus.Failed && p.CreatedAtUtc >= monthStart),
            StuckPendingPayments = await db.GroupPayments.CountAsync(p =>
                p.Status == GroupPaymentStatus.Pending && p.CreatedAtUtc < now.AddMinutes(-10)),
            PlatformFeePercent = await FeePercentAsync(db)
        };

        overview.PayoutsDueEgp = (await PayoutBalancesAsync(db)).Where(b => b.PayoutUnlocked).Sum(b => b.DueEgp);

        var recent = await db.Users.AsNoTracking().OrderByDescending(u => u.CreatedAtUtc).Take(6).ToListAsync();
        overview.RecentUsers = await ToListItemsAsync(db, recent);

        overview.RecentActions = await db.AdminAuditEntries.AsNoTracking()
            .OrderByDescending(a => a.Id).Take(8).Select(ToAuditItem).ToListAsync();

        return overview;
    }

    // =================================================================== users

    public async Task<AdminUserListResponse> GetUsersAsync(ClaimsPrincipal admin,
        string? search, string? role, string? status, int page)
    {
        RequireAdmin(admin);
        CheckPage(page);
        search = CheckSearch(search);
        await using var db = await contextFactory.CreateDbContextAsync();
        var now = DateTimeOffset.UtcNow;

        var query = db.Users.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(u => u.FullName.Contains(search) ||
                                     (u.Email != null && u.Email.Contains(search)) ||
                                     (u.PhoneNumber != null && u.PhoneNumber.Contains(search)));

        if (!string.IsNullOrWhiteSpace(role))
        {
            if (!AppRoles.All.Contains(role)) throw Error(400, "Unknown role.");
            var roleId = await db.Roles.Where(r => r.Name == role).Select(r => r.Id).FirstOrDefaultAsync();
            query = query.Where(u => db.UserRoles.Any(ur => ur.UserId == u.Id && ur.RoleId == roleId));
        }

        query = status switch
        {
            "active" => query.Where(u => !u.IsDisabled && (u.LockoutEnd == null || u.LockoutEnd <= now)),
            "disabled" => query.Where(u => u.IsDisabled),
            "locked" => query.Where(u => u.LockoutEnd != null && u.LockoutEnd > now),
            "unconfirmed" => query.Where(u => !u.EmailConfirmed),
            null or "" => query,
            _ => throw Error(400, "Unknown status filter.")
        };

        int count = await query.CountAsync();
        var rows = await query.OrderByDescending(u => u.CreatedAtUtc).ThenBy(u => u.Id)
            .Skip((page - 1) * UserPageSize).Take(UserPageSize).ToListAsync();

        return new AdminUserListResponse
        {
            Items = await ToListItemsAsync(db, rows),
            TotalCount = count, Page = page, PageSize = UserPageSize
        };
    }

    public async Task<AdminUserDetails> GetUserAsync(ClaimsPrincipal admin, string userId)
    {
        var adminId = RequireAdmin(admin);
        await using var db = await contextFactory.CreateDbContextAsync();
        var u = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == userId) ?? throw UserNotFound();
        var item = (await ToListItemsAsync(db, [u]))[0];

        var paid = db.GroupPayments.Where(p => p.StudentUserId == u.Id && p.Status == GroupPaymentStatus.Paid);
        string? parentName = u.ParentUserId is null || u.ParentLinkStatus != ParentLinks.Confirmed
            ? null
            : await db.Users.Where(p => p.Id == u.ParentUserId).Select(p => p.FullName).FirstOrDefaultAsync();

        var ownedWorkspaceDiscount = await db.Workspaces
            .Where(w => w.OwnerUserId == u.Id)
            .OrderBy(w => w.Id)
            .Select(w => (decimal?)w.PlatformFeeDiscountPercent)
            .FirstOrDefaultAsync();

        return new AdminUserDetails
        {
            Id = item.Id, FullName = item.FullName, Email = item.Email, PhoneNumber = item.PhoneNumber,
            Roles = item.Roles, CreatedAtUtc = item.CreatedAtUtc, IsDisabled = item.IsDisabled,
            IsLockedOut = item.IsLockedOut, EmailConfirmed = item.EmailConfirmed,
            DisabledAtUtc = Utc(u.DisabledAtUtc),
            LockoutEndUtc = u.LockoutEnd > DateTimeOffset.UtcNow ? u.LockoutEnd?.UtcDateTime : null,
            AccessFailedCount = u.AccessFailedCount,
            HasPassword = u.PasswordHash is not null,
            IsSelf = u.Id == adminId,
            WorkspacesOwned = await db.Workspaces.CountAsync(w => w.OwnerUserId == u.Id),
            GroupsOwned = await db.Groups.CountAsync(g => g.OwnerUserId == u.Id),
            GroupMemberships = await db.GroupMembers.CountAsync(m => m.UserId == u.Id && m.Status == GroupMemberStatus.Active),
            PaidPayments = await paid.CountAsync(),
            PaidTotalEgp = await paid.SumAsync(p => (decimal?)p.AmountEgp) ?? 0m,
            ParentUserId = parentName is null ? null : u.ParentUserId,
            ParentName = parentName,
            LinkedChildren = await db.Users.CountAsync(c => c.ParentUserId == u.Id && c.ParentLinkStatus == ParentLinks.Confirmed),
            PlatformFeeDiscountPercent = ownedWorkspaceDiscount,
            StandardPlatformFeePercent = await FeePercentAsync(db)
        };
    }

    public async Task<AdminActionResult> SetDisabledAsync(ClaimsPrincipal admin, string userId, bool disabled)
    {
        var adminId = RequireAdmin(admin);
        var user = await users.FindByIdAsync(userId) ?? throw UserNotFound();

        if (user.Id == adminId) throw Error(400, "You cannot disable your own account.");
        if (disabled && await users.IsInRoleAsync(user, AppRoles.Admin))
            throw Error(400, "Remove the admin role before disabling a platform admin.");
        if (user.IsDisabled == disabled)
            throw Error(409, disabled ? "This account is already disabled." : "This account is already enabled.");

        await using var db = await contextFactory.CreateDbContextAsync();
        var member = await OrganizationAccess.MemberAsync(db, user.Id);
        if (!disabled && member is { IsActive: false })
            throw Error(400, "The organization removed this account. It can be restored from the organization.");

        user.IsDisabled = disabled;
        user.DisabledAtUtc = disabled ? DateTime.UtcNow : null;
        Check(await users.UpdateAsync(user));

        // A new stamp signs the person out everywhere within a minute.
        Check(await users.UpdateSecurityStampAsync(user));

        // An organization goes off and on with its owner's account.
        if (member is { Kind: OrganizationMemberKind.Owner })
            await OrganizationAccess.SetActiveAsync(db, member.OrganizationId, !disabled);

        await AuditAsync(admin, disabled ? "user.disable" : "user.enable", "User", user.Id, user.Email);
        return Done(disabled ? $"{Name(user)} is disabled and will be signed out within a minute." : $"{Name(user)} can sign in again.");
    }

    public async Task<AdminActionResult> UnlockAsync(ClaimsPrincipal admin, string userId)
    {
        RequireAdmin(admin);
        var user = await users.FindByIdAsync(userId) ?? throw UserNotFound();
        Check(await users.SetLockoutEndDateAsync(user, null));
        Check(await users.ResetAccessFailedCountAsync(user));
        await AuditAsync(admin, "user.unlock", "User", user.Id, user.Email);
        return Done($"{Name(user)} is no longer locked out.");
    }

    public async Task<AdminActionResult> SendPasswordResetAsync(ClaimsPrincipal admin, string userId,
        string baseUri, CancellationToken cancellationToken = default)
    {
        RequireAdmin(admin);
        var user = await users.FindByIdAsync(userId) ?? throw UserNotFound();
        if (string.IsNullOrWhiteSpace(user.Email)) throw Error(400, "This account has no email address.");

        var token = await users.GeneratePasswordResetTokenAsync(user);
        var code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
        var link = $"{baseUri.TrimEnd('/')}/account/reset-password?email={Uri.EscapeDataString(user.Email)}&code={code}";

        try
        {
            await mail.SendResetLinkAsync(user.Email, user.FullName, link, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "Admin password reset email failed.");
            throw Error(502, "The email could not be sent. Check the email settings and try again.");
        }

        await AuditAsync(admin, "user.password-reset", "User", user.Id, user.Email);
        return Done($"A password reset link was sent to {user.Email}.");
    }

    public async Task<AdminActionResult> SetAccountTypeAsync(ClaimsPrincipal admin, string userId, SetUserRoleRequest request)
    {
        RequireAdmin(admin);
        if (!AppRoles.AccountTypes.Contains(request.Role)) throw Error(400, "Choose Teacher, Assistant, Student or Parent.");

        var user = await users.FindByIdAsync(userId) ?? throw UserNotFound();
        if (await users.IsInRoleAsync(user, AppRoles.Referrer))
            throw Error(400, "A referring account keeps its type.");
        await using (var check = await contextFactory.CreateDbContextAsync())
        {
            if (await OrganizationAccess.MemberAsync(check, user.Id) is not null)
                throw Error(400, "An organization account keeps its type.");
        }
        var current = (await users.GetRolesAsync(user)).Where(r => AppRoles.AccountTypes.Contains(r)).ToList();
        if (current.Count == 1 && current[0] == request.Role) throw Error(409, $"This account is already a {request.Role}.");

        if (current.Count > 0) Check(await users.RemoveFromRolesAsync(user, current));
        Check(await users.AddToRoleAsync(user, request.Role));

        if (request.Role == AppRoles.Teacher)
        {
            await using var db = await contextFactory.CreateDbContextAsync();
            await EnsureTeacherWorkspaceAsync(db, user);
        }

        // The person signs in again with the new account type.
        Check(await users.UpdateSecurityStampAsync(user));

        await AuditAsync(admin, "user.role", "User", user.Id,
            $"{user.Email}: {(current.Count == 0 ? "none" : string.Join("/", current))} → {request.Role}");
        return Done($"{Name(user)} is now a {request.Role}. They will be asked to sign in again.");
    }

    public async Task<AdminActionResult> SetAdminAsync(ClaimsPrincipal admin, string userId, bool makeAdmin)
    {
        var adminId = RequireAdmin(admin);
        var user = await users.FindByIdAsync(userId) ?? throw UserNotFound();
        bool isAdmin = await users.IsInRoleAsync(user, AppRoles.Admin);

        if (isAdmin == makeAdmin) throw Error(409, makeAdmin ? "This account is already an admin." : "This account is not an admin.");

        if (makeAdmin)
        {
            if (user.IsDisabled) throw Error(400, "Enable the account before making it an admin.");
            if (await users.IsInRoleAsync(user, AppRoles.Referrer))
                throw Error(400, "A referring account cannot also be an admin.");
            // Its organization's managers could reset its password.
            await using (var check = await contextFactory.CreateDbContextAsync())
            {
                if (await OrganizationAccess.MemberAsync(check, user.Id) is not null)
                    throw Error(400, "An organization account cannot also be an admin.");
            }
            Check(await users.AddToRoleAsync(user, AppRoles.Admin));
        }
        else
        {
            if (user.Id == adminId) throw Error(400, "You cannot remove your own admin role.");
            if ((await users.GetUsersInRoleAsync(AppRoles.Admin)).Count <= 1)
                throw Error(400, "ClassBridge needs at least one admin.");
            Check(await users.RemoveFromRoleAsync(user, AppRoles.Admin));
        }

        Check(await users.UpdateSecurityStampAsync(user));
        await AuditAsync(admin, makeAdmin ? "user.admin-grant" : "user.admin-revoke", "User", user.Id, user.Email);
        return Done(makeAdmin ? $"{Name(user)} is now a platform admin." : $"{Name(user)} is no longer a platform admin.");
    }

    // A discount, in percentage points, off the standard platform fee for
    // every group this teacher owns. Applies to future payments only:
    // the fee on a payment is fixed at the time it is charged.
    public async Task<AdminActionResult> SetPlatformFeeDiscountAsync(
        ClaimsPrincipal admin, string userId, SetPlatformFeeDiscountRequest request)
    {
        RequireAdmin(admin);
        Validate(request);

        var user = await users.FindByIdAsync(userId) ?? throw UserNotFound();
        await using var db = await contextFactory.CreateDbContextAsync();
        var workspace = await db.Workspaces.SingleOrDefaultAsync(w => w.OwnerUserId == userId)
            ?? throw Error(404, "This account does not own a workspace.");

        var old = workspace.PlatformFeeDiscountPercent;
        if (old == request.DiscountPercent)
            throw Error(409, "That is already the current discount.");

        workspace.PlatformFeeDiscountPercent = request.DiscountPercent;
        workspace.SettingsVersion = Guid.NewGuid();
        await db.SaveChangesAsync();

        await AuditAsync(admin, "user.platform-fee-discount", "User", user.Id,
            $"{user.Email}: {old?.ToString("0.##") ?? "none"} → {request.DiscountPercent?.ToString("0.##") ?? "none"}");

        return Done(request.DiscountPercent is { } percent
            ? $"{Name(user)} now gets a {percent:0.##} point discount on the platform fee."
            : $"{Name(user)} no longer gets a platform fee discount.");
    }

    // ================================================================== groups

    public async Task<AdminGroupListResponse> GetGroupsAsync(ClaimsPrincipal admin, string? search, string? status, int page)
    {
        RequireAdmin(admin);
        CheckPage(page);
        search = CheckSearch(search);
        await using var db = await contextFactory.CreateDbContextAsync();

        var query = db.Groups.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(g => g.Name.Contains(search) ||
                                     g.OwnerUser.FullName.Contains(search) ||
                                     (g.OwnerUser.Email != null && g.OwnerUser.Email.Contains(search)));

        query = status switch
        {
            "active" => query.Where(g => !g.IsArchived && g.SuspendedAtUtc == null),
            "suspended" => query.Where(g => g.SuspendedAtUtc != null),
            "archived" => query.Where(g => g.IsArchived),
            null or "" => query,
            _ => throw Error(400, "Unknown status filter.")
        };

        int count = await query.CountAsync();
        var items = await query.OrderByDescending(g => g.Id)
            .Skip((page - 1) * GroupPageSize).Take(GroupPageSize)
            .Select(g => new AdminGroupItem
            {
                Id = g.Id, Name = g.Name, WorkspaceName = g.Workspace.Name,
                OwnerUserId = g.OwnerUserId, OwnerName = g.OwnerUser.FullName, OwnerEmail = g.OwnerUser.Email,
                ActiveMembers = g.Members.Count(m => m.Status == GroupMemberStatus.Active),
                ActiveStudents = g.Members.Count(m => m.Status == GroupMemberStatus.Active && m.Role == GroupRole.Student),
                JoinFeeEgp = g.JoinFeeEgp,
                CollectedEgp = db.GroupPayments.Where(p => p.GroupId == g.Id && p.Status == GroupPaymentStatus.Paid)
                    .Sum(p => (decimal?)p.AmountEgp) ?? 0m,
                IsArchived = g.IsArchived,
                IsSuspended = g.SuspendedAtUtc != null,
                SuspendedAtUtc = g.SuspendedAtUtc,
                SuspensionReason = g.SuspensionReason,
                CreatedAtUtc = g.CreatedAtUtc
            }).ToListAsync();

        foreach (var item in items)
        {
            item.CreatedAtUtc = DateTime.SpecifyKind(item.CreatedAtUtc, DateTimeKind.Utc);
            item.SuspendedAtUtc = Utc(item.SuspendedAtUtc);
        }

        return new AdminGroupListResponse { Items = items, TotalCount = count, Page = page, PageSize = GroupPageSize };
    }

    public async Task<AdminActionResult> SetGroupSuspendedAsync(ClaimsPrincipal admin, int groupId, bool suspend, string? reason)
    {
        RequireAdmin(admin);
        reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (reason?.Length > 300) throw Error(400, "The reason must be 300 characters or fewer.");

        await using var db = await contextFactory.CreateDbContextAsync();
        var group = await db.Groups.SingleOrDefaultAsync(g => g.Id == groupId) ?? throw Error(404, "The group could not be found.");

        if ((group.SuspendedAtUtc is not null) == suspend)
            throw Error(409, suspend ? "This group is already suspended." : "This group is not suspended.");

        group.SuspendedAtUtc = suspend ? DateTime.UtcNow : null;
        group.SuspensionReason = suspend ? reason : null;
        await db.SaveChangesAsync();

        await AuditAsync(admin, suspend ? "group.suspend" : "group.reactivate", "Group", group.Id.ToString(CultureInfo.InvariantCulture),
            suspend && reason is not null ? $"{group.Name}: {reason}" : group.Name);
        return Done(suspend ? $"“{group.Name}” is suspended." : $"“{group.Name}” is active again.");
    }

    // Students who must pay before the teacher's earnings are released. Only
    // admins change it. Lowering it can release earnings at once; raising it
    // never takes back earnings that are already released.
    public async Task<AdminActionResult> SetPayoutMinimumAsync(ClaimsPrincipal admin, int groupId, SetPayoutMinimumRequest request)
    {
        RequireAdmin(admin);
        Validate(request);
        await using var db = await contextFactory.CreateDbContextAsync();
        var group = await db.Groups.SingleOrDefaultAsync(g => g.Id == groupId) ?? throw Error(404, "The group could not be found.");

        int old = group.MinStudentsForPayout;
        if (old == request.MinStudents) throw Error(409, $"The minimum is already {old}.");

        var now = DateTime.UtcNow;
        bool wasLocked = group.PayoutUnlockedAtUtc is null;
        group.MinStudentsForPayout = request.MinStudents;
        group.UpdatedAtUtc = now;
        await GroupBilling.RefreshPayoutUnlockAsync(db, group, now);
        await db.SaveChangesAsync();

        bool released = wasLocked && group.PayoutUnlockedAtUtc is not null;
        await AuditAsync(admin, "group.payout-minimum", "Group", group.Id.ToString(CultureInfo.InvariantCulture),
            $"{group.Name}: {old} → {request.MinStudents}{(released ? " (earnings released)" : "")}");

        return Done($"“{group.Name}” now needs {request.MinStudents} paying student(s) before payout." +
                    (released ? " The teacher's earnings are released now." :
                     !wasLocked ? " Earnings were already released and stay released." : ""));
    }

    // Read-only look inside any group for quality control: members, lessons and
    // materials, homework, quizzes with their questions and answers, sessions and
    // announcements, drafts and archived items included. Every look is audited.
    public async Task<AdminGroupInspection> InspectGroupAsync(ClaimsPrincipal admin, int groupId)
    {
        RequireAdmin(admin);
        await using var db = await contextFactory.CreateDbContextAsync();

        var head = await db.Groups.AsNoTracking().Where(g => g.Id == groupId)
            .Select(g => new
            {
                Item = new AdminGroupItem
                {
                    Id = g.Id, Name = g.Name, WorkspaceName = g.Workspace.Name,
                    OwnerUserId = g.OwnerUserId, OwnerName = g.OwnerUser.FullName, OwnerEmail = g.OwnerUser.Email,
                    ActiveMembers = g.Members.Count(m => m.Status == GroupMemberStatus.Active),
                    ActiveStudents = g.Members.Count(m => m.Status == GroupMemberStatus.Active && m.Role == GroupRole.Student),
                    JoinFeeEgp = g.JoinFeeEgp,
                    CollectedEgp = db.GroupPayments.Where(p => p.GroupId == g.Id && p.Status == GroupPaymentStatus.Paid)
                        .Sum(p => (decimal?)p.AmountEgp) ?? 0m,
                    IsArchived = g.IsArchived,
                    IsSuspended = g.SuspendedAtUtc != null,
                    SuspendedAtUtc = g.SuspendedAtUtc,
                    SuspensionReason = g.SuspensionReason,
                    CreatedAtUtc = g.CreatedAtUtc
                },
                g.WorkspaceId, g.Description, g.RenewalDay, g.MinStudentsForPayout, g.BillingInterval,
                PayoutUnlocked = g.PayoutUnlockedAtUtc != null
            })
            .FirstOrDefaultAsync() ?? throw Error(404, "The group could not be found.");

        var item = head.Item;
        item.CreatedAtUtc = U(item.CreatedAtUtc);
        item.SuspendedAtUtc = Utc(item.SuspendedAtUtc);
        int ws = head.WorkspaceId;

        var members = await db.GroupMembers.AsNoTracking().Where(m => m.GroupId == groupId)
            .OrderBy(m => m.Status).ThenBy(m => m.Role).ThenBy(m => m.User.FullName).Take(500)
            .Select(m => new { m.UserId, m.User.FullName, m.User.Email, m.Role, m.Status, m.JoinedAtUtc, m.PaidUntilUtc })
            .ToListAsync();

        var lessons = await db.Lessons.AsNoTracking().Where(l => l.GroupId == groupId && l.WorkspaceId == ws)
            .OrderByDescending(l => l.CreatedAtUtc).ThenByDescending(l => l.Id)
            .Select(l => new AdminLessonItem
            {
                Id = l.Id, Title = l.Title, Summary = l.Summary, IsArchived = l.IsArchived, CreatedAtUtc = l.CreatedAtUtc,
                Materials = l.Materials.OrderBy(m => m.UploadedAtUtc).Select(m => new AdminMaterialItem
                {
                    Id = m.Id, Title = m.Title, FileName = m.FileName, SizeBytes = m.SizeBytes,
                    IsPublished = m.IsPublished, UploadedAtUtc = m.UploadedAtUtc
                }).ToList()
            }).ToListAsync();

        var assignments = await db.Assignments.AsNoTracking().Where(a => a.GroupId == groupId && a.WorkspaceId == ws)
            .OrderByDescending(a => a.DueAtUtc)
            .Select(a => new AdminAssignmentItem
            {
                Id = a.Id, Title = a.Title, Instructions = a.Instructions, DueAtUtc = a.DueAtUtc, MaxScore = a.MaxScore,
                AllowLateSubmissions = a.AllowLateSubmissions, LatePenaltyPercent = a.LatePenaltyPercent,
                IsPublished = a.IsPublished, IsArchived = a.IsArchived,
                Submissions = db.HomeworkSubmissions.Count(s => s.AssignmentId == a.Id),
                Graded = db.HomeworkSubmissions.Count(s => s.AssignmentId == a.Id && s.GradedAtUtc != null)
            }).ToListAsync();

        var quizzes = await db.Quizzes.AsNoTracking().Where(q => q.GroupId == groupId && q.WorkspaceId == ws)
            .OrderByDescending(q => q.AvailableFromUtc)
            .Select(q => new AdminQuizItem
            {
                Id = q.Id, Title = q.Title, Description = q.Description,
                AvailableFromUtc = q.AvailableFromUtc, AvailableUntilUtc = q.AvailableUntilUtc,
                DurationMinutes = q.DurationMinutes, MaxAttempts = q.MaxAttempts, PassingPercent = q.PassingPercent,
                IsPublished = q.IsPublished, IsArchived = q.IsArchived,
                SubmittedAttempts = db.QuizAttempts.Count(t => t.QuizId == q.Id && t.SubmittedAtUtc != null)
            }).ToListAsync();

        var quizIds = quizzes.Select(q => q.Id).ToList();
        var questions = await db.QuizQuestions.AsNoTracking().Where(x => quizIds.Contains(x.QuizId))
            .OrderBy(x => x.SortOrder).ThenBy(x => x.Id)
            .Select(x => new
            {
                x.QuizId,
                Item = new AdminQuizQuestionItem
                {
                    Id = x.Id, Text = x.Text, Points = x.Points, ModelAnswer = x.ModelAnswer,
                    Options = x.Options.OrderBy(o => o.SortOrder).ThenBy(o => o.Id).Select(o => new AdminQuizOptionItem
                    {
                        Text = o.Text, MatchText = o.MatchText, IsCorrect = o.IsCorrect, SortOrder = o.SortOrder
                    }).ToList()
                },
                x.Type
            }).ToListAsync();

        foreach (var q in quizzes)
        {
            q.AvailableFromUtc = U(q.AvailableFromUtc);
            q.AvailableUntilUtc = U(q.AvailableUntilUtc);
            q.Questions = questions.Where(x => x.QuizId == q.Id).Select(x => { x.Item.Type = x.Type.ToString(); return x.Item; }).ToList();
        }

        var since = DateTime.UtcNow.AddDays(-30);
        var sessions = await db.ClassSessions.AsNoTracking()
            .Where(s => s.GroupId == groupId && s.WorkspaceId == ws && s.EndsAtUtc >= since &&
                        s.AttendanceForLessonId == null)
            .OrderBy(s => s.StartsAtUtc).Take(50)
            .Select(s => new { s.Id, s.Title, s.StartsAtUtc, s.EndsAtUtc, s.Location, s.Status })
            .ToListAsync();

        var announcements = await db.Announcements.AsNoTracking()
            .Where(a => a.WorkspaceId == ws && (a.GroupId == groupId || a.GroupId == null))
            .OrderByDescending(a => a.CreatedAtUtc).Take(50)
            .Select(a => new AdminAnnouncementItem
            {
                Id = a.Id, Title = a.Title, Body = a.Body, IsPublished = a.IsPublished, IsArchived = a.IsArchived,
                IsForThisGroup = a.GroupId == groupId, PublishedAtUtc = a.PublishedAtUtc, CreatedAtUtc = a.CreatedAtUtc
            }).ToListAsync();

        foreach (var l in lessons)
        {
            l.CreatedAtUtc = U(l.CreatedAtUtc);
            foreach (var m in l.Materials) m.UploadedAtUtc = U(m.UploadedAtUtc);
        }
        foreach (var a in assignments) a.DueAtUtc = U(a.DueAtUtc);
        foreach (var a in announcements) { a.CreatedAtUtc = U(a.CreatedAtUtc); a.PublishedAtUtc = Utc(a.PublishedAtUtc); }

        await AuditAsync(admin, "group.inspect", "Group", groupId.ToString(CultureInfo.InvariantCulture), item.Name);

        return new AdminGroupInspection
        {
            Group = item,
            Description = head.Description,
            RenewalDay = head.RenewalDay,
            BillingInterval = head.BillingInterval,
            MinStudentsForPayout = head.MinStudentsForPayout,
            PayoutUnlocked = head.PayoutUnlocked,
            Members = members.Select(m => new AdminGroupMemberItem
            {
                UserId = m.UserId,
                Name = string.IsNullOrWhiteSpace(m.FullName) ? m.Email ?? "Member" : m.FullName,
                Email = m.Email, Role = m.Role.ToString(), Status = m.Status.ToString(),
                JoinedAtUtc = U(m.JoinedAtUtc), PaidUntilUtc = Utc(m.PaidUntilUtc)
            }).ToList(),
            Lessons = lessons,
            Assignments = assignments,
            Quizzes = quizzes,
            Sessions = sessions.Select(s => new AdminSessionItem
            {
                Id = s.Id, Title = s.Title, StartsAtUtc = U(s.StartsAtUtc), EndsAtUtc = U(s.EndsAtUtc),
                Location = s.Location, Status = s.Status.ToString()
            }).ToList(),
            Announcements = announcements
        };
    }

    // The file behind a lesson material, for the group inspector. Returns the
    // StoredFiles key; the caller opens it with DbFileStore.
    public async Task<(string Key, string FileName, string ContentType)?> FindMaterialFileAsync(
        ClaimsPrincipal admin, int materialId)
    {
        RequireAdmin(admin);
        await using var db = await contextFactory.CreateDbContextAsync();
        var m = await db.LessonMaterials.AsNoTracking().Where(x => x.Id == materialId)
            .Select(x => new { x.WorkspaceId, x.StoredFileName, x.FileName, x.ContentType })
            .FirstOrDefaultAsync();
        if (m is null) return null;

        return (DbFileStore.Key(DbFileStore.MaterialsArea, m.WorkspaceId, m.StoredFileName), m.FileName, m.ContentType);
    }

    // =========================================================== organizations

    public async Task<List<AdminOrganizationItem>> GetOrganizationsAsync(ClaimsPrincipal admin, string? search)
    {
        RequireAdmin(admin);
        search = CheckSearch(search);
        await using var db = await contextFactory.CreateDbContextAsync();

        var query = db.Organizations.AsNoTracking();
        if (!string.IsNullOrEmpty(search))
        {
            query = query.Where(o => o.Name.Contains(search) || o.OwnerUser.FullName.Contains(search) ||
                                     (o.OwnerUser.Email != null && o.OwnerUser.Email.Contains(search)));
        }

        var rows = await query.OrderByDescending(o => o.CreatedAtUtc).Take(500)
            .Select(o => new
            {
                o.Id, o.Name, o.Address, o.PlacesCount, o.Phone, o.SecondPhone, o.ThirdPhone, o.OwnerUserId,
                OwnerName = o.OwnerUser.FullName, OwnerEmail = o.OwnerUser.Email, o.OwnerUser.IsDisabled,
                o.IsActive, o.CreatedAtUtc,
                Teachers = o.Members.Count(m => m.Kind == OrganizationMemberKind.Teacher && m.IsActive),
                Assistants = o.Members.Count(m => m.Kind == OrganizationMemberKind.Assistant && m.IsActive),
                Managers = o.Members.Count(m => m.Kind == OrganizationMemberKind.Manager && m.IsActive)
            })
            .ToListAsync();

        var ids = rows.Select(r => r.Id).ToList();
        var groups = await db.Groups.AsNoTracking()
            .Where(g => g.Workspace.OrganizationId != null && ids.Contains(g.Workspace.OrganizationId.Value))
            .Select(g => new
            {
                OrganizationId = g.Workspace.OrganizationId!.Value,
                g.IsArchived,
                Collected = db.GroupPayments
                    .Where(p => p.GroupId == g.Id && p.Status == GroupPaymentStatus.Paid)
                    .Sum(p => (decimal?)p.AmountEgp) ?? 0m
            })
            .ToListAsync();
        var students = await db.GroupMembers.AsNoTracking()
            .Where(m => m.Role == GroupRole.Student && m.Status == GroupMemberStatus.Active &&
                        !m.Group.IsArchived && m.Group.Workspace.OrganizationId != null &&
                        ids.Contains(m.Group.Workspace.OrganizationId.Value))
            .Select(m => new { OrganizationId = m.Group.Workspace.OrganizationId!.Value, m.UserId })
            .Distinct()
            .ToListAsync();

        return rows.Select(r => new AdminOrganizationItem
        {
            Id = r.Id,
            Name = r.Name,
            Address = r.Address,
            PlacesCount = r.PlacesCount,
            Phones = new[] { r.Phone, r.SecondPhone, r.ThirdPhone }
                .Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!).ToList(),
            OwnerUserId = r.OwnerUserId,
            OwnerName = string.IsNullOrWhiteSpace(r.OwnerName) ? r.OwnerEmail ?? "Owner" : r.OwnerName,
            OwnerEmail = r.OwnerEmail,
            OwnerIsDisabled = r.IsDisabled,
            Teachers = r.Teachers,
            Assistants = r.Assistants,
            Managers = r.Managers,
            Groups = groups.Count(g => g.OrganizationId == r.Id && !g.IsArchived),
            ActiveStudents = students.Count(s => s.OrganizationId == r.Id),
            CollectedEgp = groups.Where(g => g.OrganizationId == r.Id).Sum(g => g.Collected),
            IsActive = r.IsActive,
            CreatedAtUtc = U(r.CreatedAtUtc)
        }).ToList();
    }

    public async Task<AdminActionResult> SetOrganizationActiveAsync(
        ClaimsPrincipal admin, int organizationId, bool active)
    {
        RequireAdmin(admin);
        await using var db = await contextFactory.CreateDbContextAsync();

        var organization = await db.Organizations.AsNoTracking()
            .Where(o => o.Id == organizationId)
            .Select(o => new { o.Name, o.IsActive, o.OwnerUser.IsDisabled })
            .FirstOrDefaultAsync() ?? throw Error(404, "The organization could not be found.");

        if (organization.IsActive == active)
        {
            throw Error(409, active
                ? "This organization is already on."
                : "This organization is already switched off.");
        }

        // Its owner couldn't sign in to it anyway.
        if (active && organization.IsDisabled)
            throw Error(400, "Enable the owner's account first, on the Users page.");

        await OrganizationAccess.SetActiveAsync(db, organizationId, active);
        await AuditAsync(admin, active ? "organization.enable" : "organization.disable", "Organization",
            organizationId.ToString(CultureInfo.InvariantCulture), organization.Name);

        return Done(active
            ? $"{organization.Name} is switched on again."
            : $"{organization.Name} is switched off. Its staff are signed out within a minute.");
    }

    // ================================================================ payments

    public async Task<AdminPaymentListResponse> GetPaymentsAsync(ClaimsPrincipal admin, AdminPaymentQuery filter)
    {
        RequireAdmin(admin);
        CheckPage(filter.Page);
        await using var db = await contextFactory.CreateDbContextAsync();
        var query = FilterPayments(db, filter);

        int count = await query.CountAsync();
        var paid = query.Where(p => p.Status == GroupPaymentStatus.Paid);
        var items = await Project(db, query.OrderByDescending(p => p.Id)
            .Skip((filter.Page - 1) * PaymentPageSize).Take(PaymentPageSize)).ToListAsync();

        return new AdminPaymentListResponse
        {
            Items = Fix(items), TotalCount = count, Page = filter.Page, PageSize = PaymentPageSize,
            PaidGrossEgp = await paid.SumAsync(p => (decimal?)p.AmountEgp) ?? 0m,
            PaidFeesEgp = await paid.SumAsync(p => (decimal?)p.PlatformFeeEgp) ?? 0m
        };
    }

    public async Task<string> ExportPaymentsCsvAsync(ClaimsPrincipal admin, AdminPaymentQuery filter)
    {
        RequireAdmin(admin);
        await using var db = await contextFactory.CreateDbContextAsync();
        var rows = Fix(await Project(db, FilterPayments(db, filter).OrderByDescending(p => p.Id).Take(CsvMaxRows)).ToListAsync());

        var csv = new StringBuilder();
        csv.AppendLine("Id,Created (UTC),Paid (UTC),Group,Student,Student email,Kind,Status,Amount (EGP),Platform fee (EGP),Teacher share (EGP),Reference,Failure reason");
        foreach (var r in rows)
        {
            csv.AppendJoin(',',
                r.Id.ToString(CultureInfo.InvariantCulture),
                r.CreatedAtUtc.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                r.PaidAtUtc?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "",
                Csv(r.GroupName), Csv(r.StudentName), Csv(r.StudentEmail), r.Kind, r.Status,
                r.AmountEgp.ToString("0.00", CultureInfo.InvariantCulture),
                r.PlatformFeeEgp.ToString("0.00", CultureInfo.InvariantCulture),
                (r.AmountEgp - r.PlatformFeeEgp).ToString("0.00", CultureInfo.InvariantCulture),
                Csv(r.Reference), Csv(r.FailureReason));
            csv.AppendLine();
        }

        await AuditAsync(admin, "payments.export", "Payment", null, $"{rows.Count} row(s)");
        return csv.ToString();
    }

    private static IQueryable<GroupPayment> FilterPayments(ApplicationDbContext db, AdminPaymentQuery filter)
    {
        var query = db.GroupPayments.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(filter.Status))
            query = Enum.TryParse<GroupPaymentStatus>(filter.Status, true, out var status) && Enum.IsDefined(status)
                ? query.Where(p => p.Status == status)
                : throw Error(400, "Unknown payment status.");

        if (!string.IsNullOrWhiteSpace(filter.Kind))
            query = Enum.TryParse<GroupPaymentKind>(filter.Kind, true, out var kind) && Enum.IsDefined(kind)
                ? query.Where(p => p.Kind == kind)
                : throw Error(400, "Unknown payment kind.");

        if (filter.From is { } from)
        {
            var start = from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            query = query.Where(p => p.CreatedAtUtc >= start);
        }

        if (filter.To is { } to)
        {
            var end = to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            query = query.Where(p => p.CreatedAtUtc < end);
        }

        var search = CheckSearch(filter.Search);
        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(p => p.Group.Name.Contains(search) ||
                                     p.StudentUser.FullName.Contains(search) ||
                                     (p.StudentUser.Email != null && p.StudentUser.Email.Contains(search)) ||
                                     (p.ProviderReference != null && p.ProviderReference.Contains(search)));
        return query;
    }

    private static IQueryable<AdminPaymentItem> Project(ApplicationDbContext db, IQueryable<GroupPayment> query) =>
        query.Select(p => new AdminPaymentItem
        {
            Id = p.Id, CreatedAtUtc = p.CreatedAtUtc, PaidAtUtc = p.PaidAtUtc,
            GroupId = p.GroupId, GroupName = p.Group.Name,
            StudentUserId = p.StudentUserId, StudentName = p.StudentUser.FullName, StudentEmail = p.StudentUser.Email,
            Kind = p.CashRecordedByUserId != null ? "Cash"
                 : p.Kind == GroupPaymentKind.Join ? "Join"
                 : p.Kind == GroupPaymentKind.Lesson ? "Lesson: " + (p.Lesson != null ? p.Lesson.Title : "deleted")
                 : "Renewal",
            Status = p.Status == GroupPaymentStatus.Paid ? "Paid" : p.Status == GroupPaymentStatus.Failed ? "Failed" : "Pending",
            AmountEgp = p.AmountEgp, PlatformFeeEgp = p.PlatformFeeEgp,
            Reference = p.ProviderReference, FailureReason = p.FailureReason
        });

    private static List<AdminPaymentItem> Fix(List<AdminPaymentItem> items)
    {
        foreach (var item in items)
        {
            item.CreatedAtUtc = DateTime.SpecifyKind(item.CreatedAtUtc, DateTimeKind.Utc);
            item.PaidAtUtc = Utc(item.PaidAtUtc);
        }
        return items;
    }

    // ================================================================= payouts

    public async Task<AdminPayoutsResponse> GetPayoutsAsync(ClaimsPrincipal admin)
    {
        RequireAdmin(admin);
        await using var db = await contextFactory.CreateDbContextAsync();

        var groups = (await PayoutBalancesAsync(db))
            .Where(b => b.CollectedEgp > 0 || b.PaidOutEgp > 0)
            .OrderByDescending(b => b.PayoutUnlocked).ThenByDescending(b => b.DueEgp)
            .ToList();

        var history = await (
            from p in db.GroupPayouts.AsNoTracking()
            join u in db.Users on p.PaidByUserId equals u.Id into payers
            from u in payers.DefaultIfEmpty()
            orderby p.Id descending
            select new AdminPayoutHistoryItem
            {
                Id = p.Id, GroupId = p.GroupId, GroupName = p.Group.Name, AmountEgp = p.AmountEgp,
                Reference = p.Reference, Note = p.Note, PaidAtUtc = p.PaidAtUtc, PaidByEmail = u != null ? u.Email : null
            }).Take(100).ToListAsync();

        foreach (var h in history) h.PaidAtUtc = DateTime.SpecifyKind(h.PaidAtUtc, DateTimeKind.Utc);

        var requests = await (
            from w in db.TeacherWithdrawals.AsNoTracking()
            where w.RequestedEgp != null
            orderby w.RequestedAtUtc
            select new { w, w.User.FullName, w.User.Email }).ToListAsync();

        // Organization owners ask for their teachers' money, so name both.
        var organizations = await db.Organizations.AsNoTracking()
            .ToDictionaryAsync(o => o.OwnerUserId, o => o.Name);

        var withdrawals = requests.Select(r => new AdminWithdrawalRequest
        {
            TeacherName = (organizations.TryGetValue(r.w.UserId, out var organization) ? organization + " · " : "") +
                          (string.IsNullOrWhiteSpace(r.FullName) ? r.Email ?? "Teacher" : r.FullName),
            TeacherEmail = r.Email,
            RequestedEgp = r.w.RequestedEgp!.Value,
            RequestedAtUtc = DateTime.SpecifyKind(r.w.RequestedAtUtc ?? DateTime.UtcNow, DateTimeKind.Utc),
            Withdrawal = ReadTeacherWithdrawal(r.w)
        }).ToList();

        return new AdminPayoutsResponse { Groups = groups, History = history, Withdrawals = withdrawals };
    }

    private sealed record TeacherAccount(string Holder, string Account, string? Bank);

    // Admins get the whole account number: they have to send the money to it.
    private WithdrawalInfo? ReadTeacherWithdrawal(TeacherWithdrawal row)
    {
        if (row.Method is null || row.DetailsProtected is null) return null;
        try
        {
            var details = System.Text.Json.JsonSerializer.Deserialize<TeacherAccount>(
                dataProtection.CreateProtector("ClassBridge.Withdrawals").Unprotect(row.DetailsProtected))!;
            return new WithdrawalInfo
            {
                Method = row.Method, HolderName = details.Holder, Account = details.Account, BankName = details.Bank,
                UpdatedAtUtc = row.UpdatedAtUtc is { } at ? DateTime.SpecifyKind(at, DateTimeKind.Utc) : null
            };
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or System.Text.Json.JsonException)
        {
            logger.LogError(ex, "A teacher's withdrawal details cannot be read.");
            return null;
        }
    }

    public async Task<AdminActionResult> RecordPayoutAsync(ClaimsPrincipal admin, RecordPayoutRequest request)
    {
        var adminId = RequireAdmin(admin);
        Validate(request);
        request.AmountEgp = Math.Round(request.AmountEgp, 2);

        await using var db = await contextFactory.CreateDbContextAsync();
        var group = await db.Groups.AsNoTracking().SingleOrDefaultAsync(g => g.Id == request.GroupId)
                    ?? throw Error(404, "The group could not be found.");

        if (group.PayoutUnlockedAtUtc is null)
            throw Error(400, "This group's earnings are still on hold: not enough students have paid yet.");

        var balance = await PlatformFees.BalanceAsync(db, group.Id);
        // Fees owed on cash in the teacher's other groups come out first.
        var (free, _, _, _) = await EarningsService.BalancesAsync(db, [group.WorkspaceId]);
        var due = Math.Min(balance.Due, free);
        if (request.AmountEgp > due)
            throw Error(400, $"Only {due:N2} EGP is due to this teacher.");

        db.GroupPayouts.Add(new GroupPayout
        {
            GroupId = group.Id,
            AmountEgp = request.AmountEgp,
            Reference = string.IsNullOrWhiteSpace(request.Reference) ? null : request.Reference.Trim(),
            Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
            PaidAtUtc = DateTime.UtcNow,
            PaidByUserId = adminId
        });

        // Money sent counts against what was asked to withdraw: by the
        // teacher, or by the owner of the organization they belong to.
        var payeeId = await db.Groups.Where(g => g.Id == group.Id)
            .Select(g => g.Workspace.Organization != null ? g.Workspace.Organization.OwnerUserId : g.OwnerUserId)
            .SingleAsync();
        var asked = await db.TeacherWithdrawals.SingleOrDefaultAsync(w => w.UserId == payeeId);
        if (asked?.RequestedEgp is { } wanted)
        {
            asked.RequestedEgp = wanted > request.AmountEgp ? wanted - request.AmountEgp : null;
            if (asked.RequestedEgp is null) asked.RequestedAtUtc = null;
        }
        await db.SaveChangesAsync();

        await AuditAsync(admin, "payout.record", "Group", group.Id.ToString(CultureInfo.InvariantCulture),
            $"{group.Name}: {request.AmountEgp:N2} EGP{(request.Reference is null ? "" : $" ref {request.Reference}")}");
        return Done($"Recorded a payout of {request.AmountEgp:N2} EGP to “{group.Name}”.");
    }

    private static async Task<List<AdminPayoutGroupItem>> PayoutBalancesAsync(ApplicationDbContext db)
    {
        var paid = await db.GroupPayments.AsNoTracking()
            .Where(p => p.Status == GroupPaymentStatus.Paid)
            .GroupBy(p => p.GroupId)
            // Collected is what reached ClassBridge, so cash is left out of it.
            .Select(g => new { GroupId = g.Key, Collected = g.Sum(p => p.CashRecordedByUserId == null ? p.AmountEgp : 0m), Fees = g.Sum(p => p.PlatformFeeEgp) })
            .ToListAsync();
        var paidOut = await db.GroupPayouts.AsNoTracking()
            .GroupBy(p => p.GroupId)
            .Select(g => new { GroupId = g.Key, Amount = g.Sum(p => p.AmountEgp) })
            .ToDictionaryAsync(x => x.GroupId, x => x.Amount);

        var ids = paid.Select(p => p.GroupId).Union(paidOut.Keys).ToList();
        // An organization's groups are paid out to its owner.
        var groups = await db.Groups.AsNoTracking().Where(g => ids.Contains(g.Id))
            .Select(g => new
            {
                g.Id, g.Name, g.PayoutUnlockedAtUtc,
                OwnerName = g.Workspace.Organization != null
                    ? g.Workspace.Organization.Name + " · " + g.Workspace.Organization.OwnerUser.FullName
                    : g.OwnerUser.FullName,
                OwnerEmail = g.Workspace.Organization != null
                    ? g.Workspace.Organization.OwnerUser.Email
                    : g.OwnerUser.Email
            })
            .ToDictionaryAsync(g => g.Id);

        return ids.Where(groups.ContainsKey).Select(id =>
        {
            var p = paid.FirstOrDefault(x => x.GroupId == id);
            var g = groups[id];
            var collected = p?.Collected ?? 0m;
            var fees = p?.Fees ?? 0m;
            var outAmount = paidOut.GetValueOrDefault(id);
            return new AdminPayoutGroupItem
            {
                GroupId = id, GroupName = g.Name, OwnerName = g.OwnerName, OwnerEmail = g.OwnerEmail,
                PayoutUnlocked = g.PayoutUnlockedAtUtc is not null,
                CollectedEgp = collected, FeesEgp = fees, PaidOutEgp = outAmount,
                DueEgp = Math.Max(0m, collected - fees - outAmount)
            };
        }).ToList();
    }

    // ====================================================== providers and fee

    public async Task<AdminProvidersResponse> GetProvidersAsync(ClaimsPrincipal admin)
    {
        RequireAdmin(admin);
        await using var db = await contextFactory.CreateDbContextAsync();
        var saved = await db.PaymentProviderSettings.AsNoTracking().ToDictionaryAsync(s => s.MethodId);

        return new AdminProvidersResponse
        {
            PlatformFeePercent = await FeePercentAsync(db),
            Providers = PaymentMethods.Select(m =>
            {
                saved.TryGetValue(m.Id, out var s);
                return new AdminProviderItem
                {
                    MethodId = m.Id, Label = m.Label,
                    IsEnabled = s?.IsEnabled ?? false,
                    HasMerchantId = s?.MerchantIdProtected is not null,
                    HasApiKey = s?.ApiKeyProtected is not null,
                    HasSecretKey = s?.SecretKeyProtected is not null,
                    UpdatedAtUtc = s is null ? null : DateTime.SpecifyKind(s.UpdatedAtUtc, DateTimeKind.Utc)
                };
            }).ToList()
        };
    }

    public async Task<AdminActionResult> SaveProvidersAsync(ClaimsPrincipal admin, SaveProvidersRequest request)
    {
        RequireAdmin(admin);
        Validate(request);
        foreach (var p in request.Providers) Validate(p);
        if (request.Providers.Any(p => PaymentMethods.All(m => m.Id != p.MethodId)))
            throw Error(400, "Unknown payment method.");

        await using var db = await contextFactory.CreateDbContextAsync();
        var now = DateTime.UtcNow;
        var changes = new List<string>();

        foreach (var input in request.Providers)
        {
            var row = await db.PaymentProviderSettings.SingleOrDefaultAsync(s => s.MethodId == input.MethodId);
            if (row is null)
            {
                row = new PaymentProviderSetting { MethodId = input.MethodId };
                db.PaymentProviderSettings.Add(row);
            }

            if (row.IsEnabled != input.IsEnabled) changes.Add($"{input.MethodId} {(input.IsEnabled ? "on" : "off")}");
            row.IsEnabled = input.IsEnabled;

            // Blank keeps the saved key; keys are only ever stored encrypted.
            if (!string.IsNullOrWhiteSpace(input.MerchantId)) { row.MerchantIdProtected = Protector.Protect(input.MerchantId.Trim()); changes.Add($"{input.MethodId} merchant id"); }
            if (!string.IsNullOrWhiteSpace(input.ApiKey)) { row.ApiKeyProtected = Protector.Protect(input.ApiKey.Trim()); changes.Add($"{input.MethodId} api key"); }
            if (!string.IsNullOrWhiteSpace(input.SecretKey)) { row.SecretKeyProtected = Protector.Protect(input.SecretKey.Trim()); changes.Add($"{input.MethodId} secret key"); }
            row.UpdatedAtUtc = now;
        }

        var settings = await db.PlatformSettings.SingleOrDefaultAsync(s => s.Id == 1);
        if (settings is null)
        {
            settings = new PlatformSettings { Id = 1, PlatformFeePercent = PlatformFees.DefaultPercent };
            db.PlatformSettings.Add(settings);
        }

        var fee = Math.Round(request.PlatformFeePercent, 2);
        if (settings.PlatformFeePercent != fee)
        {
            changes.Add($"fee {settings.PlatformFeePercent:0.##}% → {fee:0.##}%");
            settings.PlatformFeePercent = fee;
            settings.UpdatedAtUtc = now;
        }

        await db.SaveChangesAsync();

        if (changes.Count > 0)
            await AuditAsync(admin, "settings.payments", "Settings", null, Truncate(string.Join(", ", changes), 500));
        return Done(changes.Count > 0 ? "Payment settings saved." : "Nothing changed.");
    }

    // ================================================================== AI key

    public async Task<AdminAiSettings> GetAiSettingsAsync(ClaimsPrincipal admin, CancellationToken cancellationToken = default)
    {
        RequireAdmin(admin);
        return await aiKeys.DescribeAsync(cancellationToken);
    }

    public async Task<AdminActionResult> SaveAiKeyAsync(ClaimsPrincipal admin, SaveAiKeyRequest request,
        CancellationToken cancellationToken = default)
    {
        RequireAdmin(admin);
        Validate(request);
        var key = request.ApiKey.Trim();

        // A key that OpenRouter refuses would stop every AI feature, so it is not saved.
        var accepted = await ai.CheckKeyAsync(key, cancellationToken);
        if (accepted == false) throw Error(400, "OpenRouter rejected this key. Nothing was changed.");

        await aiKeys.SaveAsync(key, cancellationToken);
        await AuditAsync(admin, "settings.ai-key", "Settings", null,
            accepted == true ? "New AI key saved" : "New AI key saved without a check");
        return Done(accepted == true
            ? "The new AI key is saved and in use."
            : "The key is saved, but OpenRouter could not be reached to check it.");
    }

    // Off: everyone but admins sees the assistant in red, as under maintenance.
    public async Task<AdminActionResult> SetAiAssistantAsync(ClaimsPrincipal admin, bool enabled,
        CancellationToken cancellationToken = default)
    {
        RequireAdmin(admin);
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var settings = await db.PlatformSettings.SingleOrDefaultAsync(s => s.Id == 1, cancellationToken);
        if (settings is null)
        {
            settings = new PlatformSettings { Id = 1, PlatformFeePercent = PlatformFees.DefaultPercent };
            db.PlatformSettings.Add(settings);
        }

        if (settings.AiAssistantDisabled == !enabled) return Done("Nothing changed.");
        settings.AiAssistantDisabled = !enabled;
        await db.SaveChangesAsync(cancellationToken);

        await AuditAsync(admin, "settings.ai-assistant", "Settings", null,
            enabled ? "AI assistant turned on" : "AI assistant turned off");
        return Done(enabled ? "The AI assistant is back on." : "The AI assistant is off for maintenance.");
    }

    public async Task<AdminActionResult> RemoveAiKeyAsync(ClaimsPrincipal admin, CancellationToken cancellationToken = default)
    {
        RequireAdmin(admin);
        if (!await aiKeys.RemoveAsync(cancellationToken)) return Done("Nothing changed.");

        await AuditAsync(admin, "settings.ai-key", "Settings", null, "Saved AI key removed");
        return Done("The saved AI key was removed.");
    }

    // =================================================================== audit

    public async Task<AdminAuditListResponse> GetAuditAsync(ClaimsPrincipal admin, string? search, int page)
    {
        RequireAdmin(admin);
        CheckPage(page);
        search = CheckSearch(search);
        await using var db = await contextFactory.CreateDbContextAsync();
        var query = db.AdminAuditEntries.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(a => a.Action.Contains(search) ||
                                     (a.ActorEmail != null && a.ActorEmail.Contains(search)) ||
                                     (a.Details != null && a.Details.Contains(search)) ||
                                     (a.TargetId != null && a.TargetId.Contains(search)));
        int count = await query.CountAsync();
        var items = await query.OrderByDescending(a => a.Id)
            .Skip((page - 1) * AuditPageSize).Take(AuditPageSize).Select(ToAuditItem).ToListAsync();
        foreach (var i in items) i.CreatedAtUtc = DateTime.SpecifyKind(i.CreatedAtUtc, DateTimeKind.Utc);
        return new AdminAuditListResponse { Items = items, TotalCount = count, Page = page, PageSize = AuditPageSize };
    }

    // ================================================================= helpers

    private static readonly System.Linq.Expressions.Expression<Func<AdminAuditEntry, AdminAuditItem>> ToAuditItem =
        a => new AdminAuditItem
        {
            Id = a.Id, CreatedAtUtc = a.CreatedAtUtc, ActorEmail = a.ActorEmail, Action = a.Action,
            TargetType = a.TargetType, TargetId = a.TargetId, Details = a.Details
        };

    private async Task AuditAsync(ClaimsPrincipal admin, string action, string targetType, string? targetId, string? details)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        db.AdminAuditEntries.Add(new AdminAuditEntry
        {
            ActorUserId = admin.FindFirstValue(ClaimTypes.NameIdentifier)!,
            ActorEmail = Truncate(admin.FindFirstValue(ClaimTypes.Email) ?? admin.Identity?.Name, 256),
            Action = action,
            TargetType = targetType,
            TargetId = targetId,
            Details = Truncate(details, 500),
            CreatedAtUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
    }

    private static async Task<List<AdminUserListItem>> ToListItemsAsync(ApplicationDbContext db, List<ApplicationUser> rows)
    {
        var ids = rows.Select(r => r.Id).ToList();
        var roles = await (
            from ur in db.UserRoles
            join r in db.Roles on ur.RoleId equals r.Id
            where ids.Contains(ur.UserId)
            select new { ur.UserId, r.Name }).ToListAsync();
        var now = DateTimeOffset.UtcNow;

        return rows.Select(u => new AdminUserListItem
        {
            Id = u.Id, FullName = u.FullName, Email = u.Email, PhoneNumber = u.PhoneNumber,
            Roles = roles.Where(r => r.UserId == u.Id).Select(r => r.Name!).OrderBy(n => n).ToList(),
            CreatedAtUtc = DateTime.SpecifyKind(u.CreatedAtUtc, DateTimeKind.Utc),
            IsDisabled = u.IsDisabled,
            IsLockedOut = u.LockoutEnd > now,
            EmailConfirmed = u.EmailConfirmed
        }).ToList();
    }

    private static async Task<decimal> FeePercentAsync(ApplicationDbContext db) =>
        await db.PlatformSettings.Where(s => s.Id == 1).Select(s => (decimal?)s.PlatformFeePercent).FirstOrDefaultAsync()
        ?? PlatformFees.DefaultPercent;

    // A new teacher needs a workspace to work in (same rule as start-up).
    private static async Task EnsureTeacherWorkspaceAsync(ApplicationDbContext db, ApplicationUser teacher)
    {
        var workspace = await db.Workspaces.Include(w => w.Members)
            .Where(w => w.OwnerUserId == teacher.Id).OrderBy(w => w.Id).FirstOrDefaultAsync();

        if (workspace is null)
        {
            var name = $"{(string.IsNullOrWhiteSpace(teacher.FullName) ? "Teacher" : teacher.FullName.Trim())} Workspace";
            workspace = new Workspace { Name = name.Length > 150 ? name[..150] : name, OwnerUserId = teacher.Id, IsActive = true };
            db.Workspaces.Add(workspace);
        }

        workspace.IsActive = true;
        var me = workspace.Members.FirstOrDefault(m => m.UserId == teacher.Id);
        if (me is null) workspace.Members.Add(new WorkspaceMember { UserId = teacher.Id, IsActive = true, JoinedAtUtc = DateTime.UtcNow });
        else me.IsActive = true;

        await db.SaveChangesAsync();
    }

    private static string RequireAdmin(ClaimsPrincipal user)
    {
        var id = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (user.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(id))
            throw Error(401, "Your session has expired. Please sign in again.");
        if (!user.IsInRole(AppRoles.Admin)) throw Error(403, "Only platform admins can do this.");
        return id;
    }

    private static void CheckPage(int page)
    {
        if (page < 1 || page > 100000) throw Error(400, "The page number is invalid.");
    }

    private static string? CheckSearch(string? search)
    {
        search = search?.Trim();
        if (search?.Length > 100) throw Error(400, "Search must be 100 characters or fewer.");
        return search;
    }

    private static void Validate(object request)
    {
        var results = new List<ValidationResult>();
        if (!Validator.TryValidateObject(request, new ValidationContext(request), results, true))
            throw Error(400, string.Join(" ", results.Select(r => r.ErrorMessage)));
    }

    private static void Check(IdentityResult result)
    {
        if (!result.Succeeded) throw Error(400, string.Join(" ", result.Errors.Select(e => e.Description)));
    }

    private static string Name(ApplicationUser user) =>
        string.IsNullOrWhiteSpace(user.FullName) ? user.Email ?? "The account" : user.FullName;

    private static DateTime U(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static DateTime? Utc(DateTime? value) =>
        value is null ? null : DateTime.SpecifyKind(value.Value, DateTimeKind.Utc);

    private static string? Truncate(string? value, int max) =>
        value is null || value.Length <= max ? value : value[..max];

    // Quotes a CSV cell and stops spreadsheet formula injection.
    private static string Csv(string? value)
    {
        value ??= "";
        if (value.Length > 0 && "=+-@\t\r".Contains(value[0])) value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private static AdminActionResult Done(string message) => new() { Message = message };
    private static AdminOperationException Error(int status, string message) => new(status, message);
    private static AdminOperationException UserNotFound() => Error(404, "The user could not be found.");
}
