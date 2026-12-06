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

        var state = GetState(user, group, member, now);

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
            RenewalDay = group.RenewalDay,
            PaidUntilIfPaidNowUtc =
                GroupBilling.NextRenewalAfter(from, group.RenewalDay),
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

        return await PayAsync(context, user, userId, group);
    }

    // Renew from inside the group. Null when the viewer is not a member.
    public async Task<GroupJoinResult?> RenewAsync(
        ClaimsPrincipal user,
        int groupId)
    {
        var userId = GetUserId(user);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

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

        return await PayAsync(context, user, userId, group);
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

        if (group.OwnerUserId != userId)
        {
            throw new UnauthorizedAccessException();
        }

        group.JoinToken = GroupBilling.NewJoinToken();
        group.UpdatedAtUtc = DateTime.UtcNow;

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

        if (group.OwnerUserId != userId)
        {
            throw new UnauthorizedAccessException();
        }

        var now = DateTime.UtcNow;

        var paid = context.GroupPayments
            .AsNoTracking()
            .Where(payment =>
                payment.GroupId == groupId &&
                payment.Status == GroupPaymentStatus.Paid);

        var total = await paid.SumAsync(payment =>
            (decimal?)payment.AmountEgp) ?? 0m;

        var count = await paid.CountAsync();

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

        return new GroupEarnings
        {
            TotalCollectedEgp = total,
            PaymentCount = count,
            PayingStudents = paying,
            MinStudentsForPayout = group.MinStudentsForPayout,
            PayoutUnlocked = unlocked,
            AvailableEgp = unlocked ? total : 0m,
            HeldEgp = unlocked ? 0m : total
        };
    }

    // The shared path for joining and renewing.
    private async Task<GroupJoinResult> PayAsync(
        ApplicationDbContext context,
        ClaimsPrincipal user,
        string userId,
        Group group)
    {
        var member = await context.GroupMembers
            .FirstOrDefaultAsync(item =>
                item.GroupId == group.Id &&
                item.UserId == userId);

        var now = DateTime.UtcNow;

        switch (GetState(user, group, member, now))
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
                throw new ValidationException(
                    "You are already in this group and your subscription " +
                    "is active.");
        }

        var isRenewal = member is { Status: GroupMemberStatus.Active };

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

        var payment = new GroupPayment
        {
            GroupId = group.Id,
            StudentUserId = userId,
            Kind = isRenewal
                ? GroupPaymentKind.Renewal
                : GroupPaymentKind.Join,
            Status = GroupPaymentStatus.Pending,
            AmountEgp = group.JoinFeeEgp,
            CreatedAtUtc = now
        };

        // Saved before charging, so a charge is never without a record.
        context.GroupPayments.Add(payment);
        await context.SaveChangesAsync();

        PaymentOutcome outcome;

        try
        {
            outcome = await _payments.ChargeAsync(new PaymentRequest(
                payment.Id,
                userId,
                payment.AmountEgp,
                "EGP",
                $"{group.Name} - {payment.Kind}"));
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

        var periodStart = isRenewal && member!.PaidUntilUtc > now
            ? member.PaidUntilUtc.Value
            : now;

        var paidUntil =
            GroupBilling.NextRenewalAfter(periodStart, group.RenewalDay);

        payment.Status = GroupPaymentStatus.Paid;
        payment.ProviderReference = Truncate(outcome.Reference, 100);
        payment.PaidAtUtc = now;
        payment.PeriodStartUtc = periodStart;
        payment.PeriodEndUtc = paidUntil;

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

        await EnsureStudentProfileAsync(
            context,
            group.WorkspaceId,
            userId,
            now);

        // The payment and the membership are saved together, so a student
        // is never charged without being let in.
        await context.SaveChangesAsync();

        // This payment may be the one that reaches the minimum.
        await GroupBilling.RefreshPayoutUnlockAsync(context, group, now);
        await context.SaveChangesAsync();

        return new GroupJoinResult
        {
            GroupId = group.Id,
            AmountEgp = payment.AmountEgp,
            PaidUntilUtc = paidUntil,
            Reference = payment.ProviderReference
        };
    }

    // The gradebook, homework and quizzes work with student profiles, so a
    // student who joins through a link needs one in the teacher's
    // workspace, linked to their login.
    private static async Task EnsureStudentProfileAsync(
        ApplicationDbContext context,
        int workspaceId,
        string userId,
        DateTime now)
    {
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
            return;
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
            return;
        }

        var fullName = string.IsNullOrWhiteSpace(account.FullName)
            ? email ?? "Student"
            : account.FullName.Trim();

        context.Students.Add(new Student
        {
            WorkspaceId = workspaceId,
            StudentCode = await NewStudentCodeAsync(context, workspaceId),
            FullName = fullName.Length > 150 ? fullName[..150] : fullName,
            Email = email,
            PhoneNumber = Truncate(account.PhoneNumber, 30),
            UserId = userId,
            CreatedAtUtc = now
        });
    }

    // Codes are unique inside a workspace. The teacher can edit this one.
    private static async Task<string> NewStudentCodeAsync(
        ApplicationDbContext context,
        int workspaceId)
    {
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

    private static GroupJoinState GetState(
        ClaimsPrincipal user,
        Group group,
        GroupMember? member,
        DateTime now)
    {
        if (!user.IsInRole(AppRoles.Student))
        {
            return GroupJoinState.NotAStudent;
        }

        if (group.IsArchived)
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
