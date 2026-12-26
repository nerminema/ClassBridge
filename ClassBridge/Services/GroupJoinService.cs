using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using ClassBridge.Services.Payments;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// Paid groups: the group link, paying to join, renewing, and the
// teacher's earnings.
public sealed class GroupJoinService
{
    private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;
    private readonly IPaymentGateway _payments;

    public GroupJoinService(
        IDbContextFactory<ApplicationDbContext> contextFactory,
        IPaymentGateway payments)
    {
        _contextFactory = contextFactory;
        _payments = payments;
    }

    // What the join page shows. Null when the link is not valid.
    public async Task<GroupJoinInfo?> GetJoinInfoAsync(
        ClaimsPrincipal user,
        string token)
    {
        var userId = GetUserId(user);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var group = await FindByTokenAsync(context, token);

        if (group is null)
        {
            return null;
        }

        var member = await context.GroupMembers
            .AsNoTracking()
            .FirstOrDefaultAsync(item =>
                item.GroupId == group.Id &&
                item.UserId == userId);

        var now = DateTime.UtcNow;

        var teacherName = await context.Users
            .Where(account => account.Id == group.OwnerUserId)
            .Select(account => account.FullName)
            .FirstOrDefaultAsync();

        var state = GetState(user.IsInRole(AppRoles.Student), group, member, now,
            await IsOrganizationClosedAsync(context, group));

        // A renewal that is paid early starts where the paid period ends.
        var from = member is { Status: GroupMemberStatus.Active } &&
                   member.PaidUntilUtc > now
            ? member.PaidUntilUtc.Value
            : now;

        return new GroupJoinInfo
        {
            GroupId = group.Id,
            GroupName = group.Name,
            Description = group.Description,
            TeacherName = string.IsNullOrWhiteSpace(teacherName)
                ? "Teacher"
                : teacherName,
            FeeEgp = group.JoinFeeEgp,
            BillingInterval = group.BillingInterval,
            RenewalDay = group.RenewalDay,
            PaidUntilIfPaidNowUtc = GroupBilling.PeriodEndAfter(group, from),
            State = state
        };
    }

    // Pay the fee and become a member. A member whose paid period ended
    // (or is about to) renews through the same link.
    // Null when the link is not valid.
    public async Task<GroupJoinResult?> JoinAsync(
        ClaimsPrincipal user,
        string token)
    {
        var userId = GetUserId(user);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var group = await FindByTokenAsync(context, token);

        if (group is null)
        {
            return null;
        }

        return await PayAsync(
            context, user.IsInRole(AppRoles.Student), userId, userId, group);
    }

    // Renew from inside the group. Null when the viewer is not a member.
    public async Task<GroupJoinResult?> RenewAsync(
        ClaimsPrincipal user,
        int groupId)
    {
        var userId = GetUserId(user);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        return await RenewAsync(
            context, user.IsInRole(AppRoles.Student), userId, userId, groupId);
    }

    // A parent renews a group for one of their confirmed children. Null when
    // the child is not theirs or is not in the group.
    public async Task<GroupJoinResult?> RenewForChildAsync(
        ClaimsPrincipal user,
        int childProfileId,
        int groupId)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var parentId = GetUserId(user);
        var childId = await FindChildAsync(context, user, parentId, childProfileId);

        return childId is null
            ? null
            : await RenewAsync(context, isStudent: true, childId, parentId, groupId);
    }

    // A parent buys a paid lesson for one of their confirmed children.
    public async Task<LessonPurchaseResult?> BuyLessonForChildAsync(
        ClaimsPrincipal user,
        int childProfileId,
        int lessonId)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var parentId = GetUserId(user);
        var childId = await FindChildAsync(context, user, parentId, childProfileId);

        return childId is null
            ? null
            : await BuyLessonAsync(context, childId, parentId, lessonId);
    }

    // The page sends a student profile number, so the link is checked again
    // on every payment: confirmed, to this parent, both accounts enabled.
    private static async Task<string?> FindChildAsync(
        ApplicationDbContext context,
        ClaimsPrincipal user,
        string parentId,
        int childProfileId)
    {
        if (!user.IsInRole(AppRoles.Parent) ||
            !await context.Users.AnyAsync(account =>
                account.Id == parentId && !account.IsDisabled))
        {
            throw new UnauthorizedAccessException();
        }

        return await (
            from student in context.Students
            join child in context.Users on student.UserId equals child.Id
            where student.Id == childProfileId &&
                  !student.IsArchived &&
                  child.ParentUserId == parentId &&
                  child.ParentLinkStatus == ParentLinks.Confirmed &&
                  !child.IsDisabled
            select child.Id).FirstOrDefaultAsync();
    }

    private async Task<GroupJoinResult?> RenewAsync(
        ApplicationDbContext context,
        bool isStudent,
        string userId,
        string payerId,
        int groupId)
    {
        var group = await context.Groups
            .FirstOrDefaultAsync(item => item.Id == groupId);

        var isMember = group is not null &&
            await context.GroupMembers.AnyAsync(member =>
                member.GroupId == groupId &&
                member.UserId == userId &&
                member.Role == GroupRole.Student &&
                member.Status == GroupMemberStatus.Active);

        if (group is null || !isMember)
        {
            return null;
        }

        return await PayAsync(context, isStudent, userId, payerId, group);
    }

    // Replaces the token. The old link stops working at once. Owner only.
    public async Task<bool> RegenerateLinkAsync(
        ClaimsPrincipal user,
        int groupId)
    {
        var userId = GetUserId(user);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var group = await context.Groups
            .FirstOrDefaultAsync(item => item.Id == groupId);

        if (group is null)
        {
            return false;
        }

        if (group.OwnerUserId != userId ||
            await OrganizationAccess.IsClosedAsync(context, group.WorkspaceId))
        {
            throw new UnauthorizedAccessException();
        }

        group.JoinToken = GroupBilling.NewJoinToken();
        group.UpdatedAtUtc = DateTime.UtcNow;

        WorkspaceAudit.Add(context, group.WorkspaceId, user, "group.new-link", "Group",
            group.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), group.Name,
            "The old group link stopped working");

        await context.SaveChangesAsync();

        return true;
    }

    // Owner only. Null when the group does not exist.
    public async Task<GroupEarnings?> GetEarningsAsync(
        ClaimsPrincipal user,
        int groupId)
    {
        var userId = GetUserId(user);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var group = await context.Groups
            .FirstOrDefaultAsync(item => item.Id == groupId);

        if (group is null)
        {
            return null;
        }

        if (group.OwnerUserId != userId ||
            await OrganizationAccess.IsClosedAsync(context, group.WorkspaceId))
        {
            throw new UnauthorizedAccessException();
        }

        // An organization's teacher sees the group's money only when the
        // organization allows it.
        if (!await OrganizationAccess.MaySeeOwnEarningsAsync(context, userId!))
        {
            throw new UnauthorizedAccessException();
        }

        var organizationTeacher = await OrganizationAccess.MemberAsync(context, userId!) is not null;

        var now = DateTime.UtcNow;

        var balance = await PlatformFees.BalanceAsync(context, groupId);

        var paying = await GroupBilling.CountPayingStudentsAsync(
            context,
            groupId,
            now);

        // Covers a minimum that was lowered, or payments from before.
        if (group.PayoutUnlockedAtUtc is null &&
            paying >= group.MinStudentsForPayout)
        {
            group.PayoutUnlockedAtUtc = now;
            await context.SaveChangesAsync();
        }

        var unlocked = group.PayoutUnlockedAtUtc is not null;

        if (organizationTeacher)
        {
            // Without what was paid while another teacher had the group.
            var mine = await context.GroupPayments.AsNoTracking()
                .Where(p => p.GroupId == groupId && p.Status == GroupPaymentStatus.Paid &&
                            (p.TeacherUserId == null || p.TeacherUserId == userId))
                .GroupBy(_ => 1)
                .Select(g => new { Gross = g.Sum(p => p.AmountEgp), Fee = g.Sum(p => p.PlatformFeeEgp), Count = g.Count() })
                .FirstOrDefaultAsync();

            return new GroupEarnings
            {
                ForOrganization = true,
                TotalCollectedEgp = mine?.Gross ?? 0m,
                PlatformFeesEgp = mine?.Fee ?? 0m,
                PaymentCount = mine?.Count ?? 0,
                PayingStudents = paying,
                MinStudentsForPayout = group.MinStudentsForPayout,
                PayoutUnlocked = unlocked
            };
        }

        // Available = what ClassBridge still owes the teacher: collected,
        // minus the platform fee, minus what was already paid out.
        return new GroupEarnings
        {
            TotalCollectedEgp = balance.Collected,
            PlatformFeesEgp = balance.Fees,
            PaidOutEgp = balance.PaidOut,
            PaymentCount = balance.PaymentCount,
            PayingStudents = paying,
            MinStudentsForPayout = group.MinStudentsForPayout,
            PayoutUnlocked = unlocked,
            AvailableEgp = unlocked ? balance.Due : 0m,
            HeldEgp = unlocked ? 0m : balance.Net
        };
    }

    // The shared path for joining and renewing. userId is the student,
    // payerId whoever is paying: the student, or their parent.
    private async Task<GroupJoinResult> PayAsync(
        ApplicationDbContext context,
        bool isStudent,
        string userId,
        string payerId,
        Group group)
    {
        var member = await context.GroupMembers
            .FirstOrDefaultAsync(item =>
                item.GroupId == group.Id &&
                item.UserId == userId);

        var now = DateTime.UtcNow;

        switch (GetState(isStudent, group, member, now, await IsOrganizationClosedAsync(context, group)))
        {
            case GroupJoinState.NotAStudent:
                throw new ValidationException(
                    "Only student accounts can join a group with a link.");

            case GroupJoinState.Closed:
                throw new ValidationException("This group is closed.");

            case GroupJoinState.Banned:
                throw new ValidationException(
                    "You cannot join this group. Contact the teacher.");

            case GroupJoinState.AlreadyMember:
                throw new ValidationException(payerId == userId
                    ? "You are already in this group and your subscription " +
                      "is active."
                    : "This subscription is already paid.");
        }

        var isRenewal = member is { Status: GroupMemberStatus.Active };

        var periodStart = isRenewal && member!.PaidUntilUtc > now
            ? member.PaidUntilUtc.Value
            : now;

        var paidUntil = GroupBilling.PeriodEndAfter(group, periodStart);

        // Per-lesson groups are free to join; students pay for each lesson.
        GroupPayment? payment = null;

        if (group.BillingInterval != BillingInterval.PerLesson)
        {
            payment = await ChargeAsync(
                context,
                group,
                userId,
                payerId,
                isRenewal ? GroupPaymentKind.Renewal : GroupPaymentKind.Join,
                group.JoinFeeEgp,
                lessonId: null,
                $"{group.Name} - {(isRenewal ? "Renewal" : "Join")}");

            payment.PeriodStartUtc = periodStart;
            payment.PeriodEndUtc = paidUntil;
        }

        if (member is null)
        {
            context.GroupMembers.Add(new GroupMember
            {
                GroupId = group.Id,
                UserId = userId,
                Role = GroupRole.Student,
                Status = GroupMemberStatus.Active,
                JoinedAtUtc = now,
                PaidUntilUtc = paidUntil
            });
        }
        else
        {
            member.Role = GroupRole.Student;
            member.Status = GroupMemberStatus.Active;
            member.PaidUntilUtc = paidUntil;

            if (!isRenewal)
            {
                member.JoinedAtUtc = now;
            }
        }

        var newProfile = await EnsureStudentProfileAsync(
            context,
            group,
            userId,
            now);

        // The payment and the membership are saved together, so a student
        // is never charged without being let in.
        await SaveWithFreeCodeAsync(context, group, newProfile);

        // This payment may be the one that reaches the minimum.
        await GroupBilling.RefreshPayoutUnlockAsync(context, group, now);
        await context.SaveChangesAsync();

        return new GroupJoinResult
        {
            GroupId = group.Id,
            AmountEgp = payment?.AmountEgp ?? 0m,
            PaidUntilUtc = paidUntil,
            Reference = payment?.ProviderReference
        };
    }

    // A student buys one paid lesson of a group they are in. Null when the
    // lesson does not exist or the viewer cannot see it.
    public async Task<LessonPurchaseResult?> BuyLessonAsync(
        ClaimsPrincipal user,
        int lessonId)
    {
        var userId = GetUserId(user);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        return await BuyLessonAsync(context, userId, userId, lessonId);
    }

    private async Task<LessonPurchaseResult?> BuyLessonAsync(
        ApplicationDbContext context,
        string userId,
        string payerId,
        int lessonId)
    {
        var lesson = await context.Lessons
            .AsNoTracking()
            .FirstOrDefaultAsync(item =>
                item.Id == lessonId &&
                !item.IsArchived &&
                item.GroupId != null);

        if (lesson is null)
        {
            return null;
        }

        var group = await context.Groups
            .FirstAsync(item => item.Id == lesson.GroupId);

        var member = await context.GroupMembers
            .AsNoTracking()
            .FirstOrDefaultAsync(item =>
                item.GroupId == group.Id &&
                item.UserId == userId &&
                item.Status == GroupMemberStatus.Active);

        if (member is null || group.IsArchived)
        {
            return null;
        }

        if (member.Role != GroupRole.Student)
        {
            throw new ValidationException(
                "Teachers and assistants already have every lesson.");
        }

        var now = DateTime.UtcNow;

        if (group.SuspendedAtUtc is not null)
        {
            throw new ValidationException(
                "This group is suspended and takes no payments right now.");
        }

        if (await IsOrganizationClosedAsync(context, group))
        {
            throw new ValidationException("This group is closed.");
        }

        if (GroupBilling.IsLapsed(member.Role, member.PaidUntilUtc, now))
        {
            throw new ValidationException(payerId == userId
                ? "Renew your group subscription first, then buy the lesson."
                : "Renew the group subscription first, then buy the lesson.");
        }

        var price = LessonPricing.EffectivePrice(
            lesson.PriceEgp,
            group.BillingInterval,
            group.JoinFeeEgp);

        if (price <= 0)
        {
            throw new ValidationException(
                "This lesson is included for free.");
        }

        if ((await GroupBilling.BoughtLessonIdsAsync(context, userId, [lessonId])).Count > 0)
        {
            throw new ValidationException(payerId == userId
                ? "You already bought this lesson."
                : "This lesson is already paid for.");
        }

        var payment = await ChargeAsync(
            context,
            group,
            userId,
            payerId,
            GroupPaymentKind.Lesson,
            price,
            lessonId,
            $"{group.Name} - {lesson.Title}");

        await context.SaveChangesAsync();

        await GroupBilling.RefreshPayoutUnlockAsync(context, group, now);
        await context.SaveChangesAsync();

        return new LessonPurchaseResult
        {
            LessonId = lessonId,
            AmountEgp = payment.AmountEgp,
            Reference = payment.ProviderReference
        };
    }

    // Records the payment, charges it, and marks it Paid. Throws a
    // ValidationException (with the payment saved as Failed) when the
    // charge does not go through. The caller saves the context again.
    private async Task<GroupPayment> ChargeAsync(
        ApplicationDbContext context,
        Group group,
        string userId,
        string payerId,
        GroupPaymentKind kind,
        decimal amountEgp,
        int? lessonId,
        string description)
    {
        var now = DateTime.UtcNow;

        // A second click while the first payment is still running would
        // charge twice.
        var recently = now.AddMinutes(-2);

        if (await context.GroupPayments.AnyAsync(payment =>
                payment.GroupId == group.Id &&
                payment.StudentUserId == userId &&
                payment.Status == GroupPaymentStatus.Pending &&
                payment.CreatedAtUtc > recently))
        {
            throw new ValidationException(
                "A payment is already in progress. Please wait a moment.");
        }

        // The platform fee is fixed now, so later changes don't rewrite it.
        var standardPercent = await context.PlatformSettings
            .Where(settings => settings.Id == 1)
            .Select(settings => (decimal?)settings.PlatformFeePercent)
            .FirstOrDefaultAsync() ?? PlatformFees.DefaultPercent;

        var discountPercent = await context.Workspaces
            .Where(workspace => workspace.Id == group.WorkspaceId)
            .Select(workspace => workspace.PlatformFeeDiscountPercent)
            .FirstOrDefaultAsync();

        var feePercent = PlatformFees.EffectivePercent(standardPercent, discountPercent);

        var payment = new GroupPayment
        {
            GroupId = group.Id,
            StudentUserId = userId,
            PaidByUserId = payerId,
            Kind = kind,
            LessonId = lessonId,
            Status = GroupPaymentStatus.Pending,
            AmountEgp = amountEgp,
            PlatformFeeEgp = PlatformFees.FeeFor(amountEgp, feePercent),
            CreatedAtUtc = now
        };

        await ReferralShare.ApplyAsync(context, payment, group.WorkspaceId);

        // Saved before charging, so a charge is never without a record.
        context.GroupPayments.Add(payment);
        await context.SaveChangesAsync();

        PaymentOutcome outcome;

        try
        {
            outcome = await _payments.ChargeAsync(new PaymentRequest(
                payment.Id,
                payerId,
                payment.AmountEgp,
                "EGP",
                Truncate(description, 200)!));
        }
        catch (Exception)
        {
            payment.Status = GroupPaymentStatus.Failed;
            payment.FailureReason = "The payment gateway is unavailable.";
            await context.SaveChangesAsync();

            throw new ValidationException(
                "The payment could not be processed. Please try again.");
        }

        if (!outcome.Succeeded)
        {
            payment.Status = GroupPaymentStatus.Failed;
            payment.FailureReason = Truncate(outcome.Error, 300);
            await context.SaveChangesAsync();

            throw new ValidationException(
                outcome.Error ?? "The payment was declined.");
        }

        payment.Status = GroupPaymentStatus.Paid;
        payment.ProviderReference = Truncate(outcome.Reference, 100);
        payment.PaidAtUtc = now;

        return payment;
    }

    // The gradebook, homework and quizzes work with student profiles, so a
    // student who joins through a link needs one in the teacher's
    // workspace, linked to their login. Returns the profile when it is new.
    private static async Task<Student?> EnsureStudentProfileAsync(
        ApplicationDbContext context,
        Group group,
        string userId,
        DateTime now)
    {
        var workspaceId = group.WorkspaceId;

        var account = await context.Users
            .FirstAsync(item => item.Id == userId);

        var membership = await context.WorkspaceMembers
            .FirstOrDefaultAsync(item =>
                item.WorkspaceId == workspaceId &&
                item.UserId == userId);

        if (membership is null)
        {
            context.WorkspaceMembers.Add(new WorkspaceMember
            {
                WorkspaceId = workspaceId,
                UserId = userId,
                IsActive = true,
                JoinedAtUtc = now
            });
        }
        else
        {
            membership.IsActive = true;
        }

        var profile = await context.Students
            .FirstOrDefaultAsync(student =>
                student.WorkspaceId == workspaceId &&
                student.UserId == userId);

        if (profile is not null)
        {
            // They paid to be here again, so an archived profile comes back.
            profile.IsArchived = false;
            return null;
        }

        // The teacher may already have a profile for this student without
        // a login. Match it by email and link it.
        var email = account.Email?.Trim();

        if (!string.IsNullOrEmpty(email))
        {
            profile = await context.Students
                .FirstOrDefaultAsync(student =>
                    student.WorkspaceId == workspaceId &&
                    student.UserId == null &&
                    !student.IsArchived &&
                    student.Email == email);
        }

        if (profile is not null)
        {
            profile.UserId = userId;
            profile.UpdatedAtUtc = now;
            return null;
        }

        var fullName = string.IsNullOrWhiteSpace(account.FullName)
            ? email ?? "Student"
            : account.FullName.Trim();

        var created = new Student
        {
            WorkspaceId = workspaceId,
            StudentCode = await NewStudentCodeAsync(context, group),
            FullName = fullName.Length > 150 ? fullName[..150] : fullName,
            Email = email,
            PhoneNumber = Truncate(account.PhoneNumber, 30),
            UserId = userId,
            CreatedAtUtc = now
        };

        context.Students.Add(created);
        return created;
    }

    // Two students joining at the same moment can be given the same next
    // number. The second one takes the number after it; the charge and the
    // membership stay in the context and are saved with it.
    private static async Task SaveWithFreeCodeAsync(
        ApplicationDbContext context,
        Group group,
        Student? newProfile)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await context.SaveChangesAsync();
                return;
            }
            catch (DbUpdateException) when (newProfile is not null && attempt < 50)
            {
                var code = newProfile.StudentCode;

                // Any other failure is not ours to retry.
                if (!await context.Students.AnyAsync(student =>
                        student.WorkspaceId == group.WorkspaceId &&
                        student.StudentCode == code))
                {
                    throw;
                }

                newProfile.StudentCode = await NewStudentCodeAsync(context, group);
            }
        }
    }

    // Codes are unique inside a workspace. The teacher can edit this one.
    internal static async Task<string> NewStudentCodeAsync(
        ApplicationDbContext context,
        Group group)
    {
        var workspaceId = group.WorkspaceId;

        // The group's own sequence: one more than the highest number already
        // used with this prefix in the workspace, archived students included.
        if (group.StudentCodeStart is { } start)
        {
            var prefix = group.StudentCodePrefix ?? string.Empty;

            var used = await context.Students
                .Where(student => student.WorkspaceId == workspaceId &&
                    student.StudentCode.StartsWith(prefix))
                .Select(student => student.StudentCode)
                .ToListAsync();

            var next = used
                .Select(code => StudentCodeSequence.NumberOf(code, prefix) + 1)
                .Append(long.Parse(start, System.Globalization.CultureInfo.InvariantCulture))
                .Max()!.Value;

            return StudentCodeSequence.Format(prefix, start, next);
        }

        for (var attempt = 0; attempt < 20; attempt++)
        {
            var code = $"L{Random.Shared.Next(100000, 1000000)}";

            if (!await context.Students.AnyAsync(student =>
                    student.WorkspaceId == workspaceId &&
                    student.StudentCode == code))
            {
                return code;
            }
        }

        throw new InvalidOperationException(
            "Could not create a student code.");
    }

    // A switched-off organization takes no new students or money.
    private static Task<bool> IsOrganizationClosedAsync(ApplicationDbContext context, Group group) =>
        context.Workspaces.AnyAsync(workspace =>
            workspace.Id == group.WorkspaceId && workspace.OrganizationId != null && !workspace.IsActive);

    private static GroupJoinState GetState(
        bool isStudent,
        Group group,
        GroupMember? member,
        DateTime now,
        bool organizationClosed)
    {
        if (!isStudent)
        {
            return GroupJoinState.NotAStudent;
        }

        if (group.IsArchived || group.SuspendedAtUtc is not null || organizationClosed)
        {
            return GroupJoinState.Closed;
        }

        if (member?.Status == GroupMemberStatus.Banned)
        {
            return GroupJoinState.Banned;
        }

        if (member is not { Status: GroupMemberStatus.Active })
        {
            return GroupJoinState.CanJoin;
        }

        // Staff open the group; only students renew.
        if (member.Role != GroupRole.Student)
        {
            return GroupJoinState.AlreadyMember;
        }

        return GroupBilling.CanRenew(member.PaidUntilUtc, now)
            ? GroupJoinState.NeedsRenewal
            : GroupJoinState.AlreadyMember;
    }

    private static async Task<Group?> FindByTokenAsync(
        ApplicationDbContext context,
        string? token)
    {
        token = token?.Trim();

        // Tokens are 32 hex characters; anything else cannot match.
        if (string.IsNullOrEmpty(token) || token.Length > 64)
        {
            return null;
        }

        // Tracked on purpose: joining may set the group's payout flag.
        return await context.Groups
            .FirstOrDefaultAsync(group => group.JoinToken == token);
    }

    private static string? Truncate(string? value, int max) =>
        value is null || value.Length <= max ? value : value[..max];

    private static string GetUserId(ClaimsPrincipal user)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);

        if (user.Identity?.IsAuthenticated != true ||
            string.IsNullOrWhiteSpace(userId))
        {
            throw new UnauthorizedAccessException();
        }

        return userId;
    }
}
