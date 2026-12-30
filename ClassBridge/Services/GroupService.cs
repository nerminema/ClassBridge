using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// Teaching groups: creating them, who may manage whom inside a group,
// and the classroom (everything that belongs to the group).
public sealed class GroupService
{
    private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;

    public GroupService(
        IDbContextFactory<ApplicationDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    // A1 My groups: every group where the viewer is an active member.
    // The owner also sees their archived groups.
    public async Task<List<GroupCard>> GetMyGroupsAsync(ClaimsPrincipal user)
    {
        var userId = GetUserId(user);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var now = DateTime.UtcNow;

        var rows = await context.GroupMembers
            .AsNoTracking()
            .StillOpen()
            .Where(member =>
                member.UserId == userId &&
                member.Status == GroupMemberStatus.Active &&
                (!member.Group.IsArchived ||
                 member.Group.OwnerUserId == userId))
            .OrderBy(member => member.Group.IsArchived)
            .ThenBy(member => member.Group.Name)
            .Select(member => new
            {
                Card = new GroupCard
                {
                    Id = member.GroupId,
                    Name = member.Group.Name,
                    Description = member.Group.Description,
                    SubjectId = member.Group.SubjectId,
                    SubjectName = member.Group.Subject != null ? member.Group.Subject.Name : null,
                    TermId = member.Group.TermId,
                    TermName = member.Group.Term != null ? member.Group.Term.Name : null,
                    Role = member.Role,
                    IsArchived = member.Group.IsArchived,
                    IsSuspended = member.Group.SuspendedAtUtc != null,
                    FeeEgp = member.Group.JoinFeeEgp,
                    BillingInterval = member.Group.BillingInterval,
                    PaidUntilUtc = member.Role == GroupRole.Student ? member.PaidUntilUtc : null,
                    MemberCount = member.Group.Members.Count(item =>
                        item.Status == GroupMemberStatus.Active),

                    // Counted for staff only; students don't see others' billing.
                    ActiveStudents = member.Role == GroupRole.Student ? 0 :
                        member.Group.Members.Count(item =>
                            item.Status == GroupMemberStatus.Active &&
                            item.Role == GroupRole.Student),
                    PaidUpStudents = member.Role == GroupRole.Student ? 0 :
                        member.Group.Members.Count(item =>
                            item.Status == GroupMemberStatus.Active &&
                            item.Role == GroupRole.Student &&
                            item.PaidUntilUtc > now),
                    JoinPath = member.Group.OwnerUserId == userId && !member.Group.IsArchived
                        ? "/join/" + member.Group.JoinToken
                        : null
                },
                member.Group.RenewalDay
            })
            .ToListAsync();

        foreach (var row in rows)
        {
            var card = row.Card;
            card.NextRenewalUtc = BillingCycle.PeriodEndAfter(
                card.BillingInterval,
                row.RenewalDay,
                now);
            card.PaidUntilUtc = card.PaidUntilUtc is { } paid
                ? DateTime.SpecifyKind(paid, DateTimeKind.Utc)
                : null;

            if (card.Role == GroupRole.Student)
            {
                card.SubscriptionExpired =
                    GroupBilling.IsLapsed(card.Role, card.PaidUntilUtc, now);
                card.CanRenew = GroupBilling.CanRenew(card.PaidUntilUtc, now);
            }
        }

        return rows.Select(row => row.Card).ToList();
    }

    // Active groups of the teacher's workspace, for the group pickers.
    // An assistant gets only the groups they assist.
    public async Task<List<GroupOption>> GetOptionsAsync(ClaimsPrincipal user)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var scope = await StaffAccess.ResolveAsync(context, user);
        var workspaceId = scope.WorkspaceId;
        var all = scope.IsOwner;
        var groups = scope.GroupIds;

        return await context.Groups
            .AsNoTracking()
            .Where(group =>
                group.WorkspaceId == workspaceId &&
                !group.IsArchived &&
                (all || groups.Contains(group.Id)))
            .OrderBy(group => group.Name)
            .Select(group => new GroupOption
            {
                Id = group.Id,
                Name = group.Name,
                BillingInterval = group.BillingInterval,
                FeeEgp = group.JoinFeeEgp
            })
            .ToListAsync();
    }

    // A7 Create group: the creator becomes the group's Teacher.
    public async Task<GroupDetails> CreateGroupAsync(
        ClaimsPrincipal user,
        SaveGroupRequest request)
    {
        // Bad input is refused before anything is read.
        var input = Normalize(request);
        var userId = GetUserId(user);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetTeacherWorkspaceIdAsync(context, user);
        var groupId = await AddGroupAsync(context, user, workspaceId, userId, input);

        return await GetGroupAsync(user, groupId)
            ?? throw new InvalidOperationException(
                "The group could not be loaded after saving.");
    }

    // A group an organization makes for one of its teachers. The caller has
    // checked that the actor may do this in that workspace.
    public async Task<int> CreateForTeacherAsync(
        ApplicationDbContext context,
        ClaimsPrincipal actor,
        int workspaceId,
        string teacherUserId,
        SaveGroupRequest request) =>
        await AddGroupAsync(context, actor, workspaceId, teacherUserId, Normalize(request));

    private async Task<int> AddGroupAsync(
        ApplicationDbContext context,
        ClaimsPrincipal actor,
        int workspaceId,
        string teacherUserId,
        SaveGroupRequest input)
    {
        var (subjectName, termName) = await CheckCatalogAsync(
            context, workspaceId, input, current: null);

        var group = new Group
        {
            WorkspaceId = workspaceId,
            OwnerUserId = teacherUserId,
            Name = input.Name,
            Description = input.Description,
            SubjectId = input.SubjectId,
            TermId = input.TermId,
            JoinFeeEgp = input.JoinFeeEgp,
            BillingInterval = input.BillingInterval,
            RenewalDay = input.RenewalDay,
            // Not the teacher's choice: ClassBridge sets it, admins change it.
            MinStudentsForPayout = GroupPricing.DefaultMinStudents,
            StudentCodePrefix = input.CodePrefix,
            StudentCodeStart = input.CodeStart,
            JoinToken = GroupBilling.NewJoinToken()
        };

        group.Members.Add(new GroupMember
        {
            UserId = teacherUserId,
            Role = GroupRole.Teacher,
            Status = GroupMemberStatus.Active
        });

        context.Groups.Add(group);

        // Saved first so the audit entries below can carry the group id;
        // the transaction drops the group again if an assistant is refused.
        await using var transaction = await context.Database.BeginTransactionAsync();
        await context.SaveChangesAsync();

        WorkspaceAudit.Add(context, workspaceId, actor, "group.create", "Group",
            Id(group.Id), group.Name,
            Join(BillingCycle.PriceText(group.BillingInterval, group.JoinFeeEgp),
                subjectName is null ? null : "subject " + subjectName,
                termName is null ? null : "term " + termName));

        if (input.AssistantUserIds is { } assistants)
        {
            await SyncAssistantsAsync(context, actor, group, assistants, DateTime.UtcNow);
        }

        await context.SaveChangesAsync();
        await AddWorkspaceAssistantsAsync(context, workspaceId, group.Id);
        await transaction.CommitAsync();

        return group.Id;
    }

    // Assistants given the whole workspace join each new group as well.
    private static async Task AddWorkspaceAssistantsAsync(
        ApplicationDbContext context, int workspaceId, int groupId)
    {
        var value = workspaceId.ToString();
        var missing = await context.Users
            .Where(account => !account.IsDisabled &&
                context.UserClaims.Any(claim => claim.UserId == account.Id &&
                    claim.ClaimType == StaffClaims.AllGroups && claim.ClaimValue == value) &&
                context.UserRoles.Any(link => link.UserId == account.Id &&
                    context.Roles.Any(role => role.Id == link.RoleId && role.Name == AppRoles.Assistant)) &&
                !context.GroupMembers.Any(member => member.GroupId == groupId && member.UserId == account.Id))
            .Select(account => account.Id)
            .ToListAsync();

        // One who has since moved to another teacher is left out, not refused.
        var allowed = new List<string>();

        foreach (var id in missing)
        {
            if (await OrganizationAccess.AssistantProblemAsync(context, workspaceId, id) is null)
            {
                allowed.Add(id);
            }
        }

        if (allowed.Count == 0) return;

        context.GroupMembers.AddRange(allowed.Select(id => new GroupMember
        {
            GroupId = groupId,
            UserId = id,
            Role = GroupRole.Assistant,
            Status = GroupMemberStatus.Active
        }));
        await context.SaveChangesAsync();
    }

    // Returns null when the group does not exist or the viewer is not an
    // active member. Archived groups open for their owner only.
    public async Task<GroupDetails?> GetGroupAsync(
        ClaimsPrincipal user,
        int groupId)
    {
        var userId = GetUserId(user);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var viewer = await FindViewerAsync(context, groupId, userId);

        if (viewer is null)
        {
            return null;
        }

        var details = await context.Groups
            .AsNoTracking()
            .Where(group => group.Id == groupId)
            .Select(group => new GroupDetails
            {
                Id = group.Id,
                Name = group.Name,
                Description = group.Description,
                SubjectId = group.SubjectId,
                SubjectName = group.Subject != null ? group.Subject.Name : null,
                TermId = group.TermId,
                TermName = group.Term != null ? group.Term.Name : null,
                IsArchived = group.IsArchived,
                IsSuspended = group.SuspendedAtUtc != null,
                SuspensionReason = group.SuspensionReason,
                CreatedAtUtc = group.CreatedAtUtc,
                MyRole = viewer.Role,
                ManageStudents = viewer.Role == GroupRole.Teacher || (viewer.Role == GroupRole.Assistant && viewer.ManageStudents),
                IsOwner = group.OwnerUserId == userId,
                MemberCount = group.Members.Count(member =>
                    member.Status == GroupMemberStatus.Active),
                JoinFeeEgp = group.JoinFeeEgp,
                BillingInterval = group.BillingInterval,
                RenewalDay = group.RenewalDay,
                MinStudentsForPayout = group.MinStudentsForPayout,
                CodePrefix = group.OwnerUserId == userId ? group.StudentCodePrefix : null,
                CodeStart = group.OwnerUserId == userId ? group.StudentCodeStart : null,

                // Only the owner gets the link.
                JoinPath = group.OwnerUserId == userId
                    ? "/join/" + group.JoinToken
                    : null
            })
            .FirstOrDefaultAsync();

        if (details is null)
        {
            return null;
        }

        var now = DateTime.UtcNow;

        details.NextRenewalUtc = BillingCycle.PeriodEndAfter(
            details.BillingInterval,
            details.RenewalDay,
            now);

        if (GroupAccess.IsStaff(viewer.Role))
        {
            var students = context.GroupMembers.Where(member =>
                member.GroupId == groupId &&
                member.Role == GroupRole.Student &&
                member.Status == GroupMemberStatus.Active);

            details.ActiveStudents = await students.CountAsync();
            details.PaidUpStudents =
                await students.CountAsync(member => member.PaidUntilUtc > now);

            details.AssistantUserIds = await context.GroupMembers
                .Where(member =>
                    member.GroupId == groupId &&
                    member.Role == GroupRole.Assistant &&
                    member.Status == GroupMemberStatus.Active)
                .Select(member => member.UserId)
                .ToListAsync();
        }

        if (viewer.Role == GroupRole.Student)
        {
            details.PaidUntilUtc = viewer.PaidUntilUtc is { } paid
                ? DateTime.SpecifyKind(paid, DateTimeKind.Utc)
                : null;
            details.SubscriptionExpired = GroupBilling.IsLapsed(
                viewer.Role,
                viewer.PaidUntilUtc,
                now);
            details.CanRenew =
                GroupBilling.CanRenew(viewer.PaidUntilUtc, now);
        }

        return details;
    }

    // Group settings: only the owner.
    public async Task<GroupDetails?> UpdateGroupAsync(
        ClaimsPrincipal user,
        int groupId,
        SaveGroupRequest request)
    {
        var input = Normalize(request);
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

        var now = DateTime.UtcNow;

        var (subjectName, termName) = await CheckCatalogAsync(
            context, group.WorkspaceId, input, group);

        var changes = new List<string>();

        if (group.Name != input.Name)
            changes.Add($"name \"{group.Name}\" → \"{input.Name}\"");
        if (group.BillingInterval != input.BillingInterval || group.JoinFeeEgp != input.JoinFeeEgp)
        {
            changes.Add(PlanChange(group.BillingInterval, group.JoinFeeEgp,
                input.BillingInterval, input.JoinFeeEgp));
            await CloseRequestsAsync(context, group.Id, PriceRequestStatus.Superseded, now);
        }
        if (group.RenewalDay != input.RenewalDay && BillingCycle.IsRecurring(input.BillingInterval))
            changes.Add($"renewal day {group.RenewalDay} → {input.RenewalDay}");
        if (group.SubjectId != input.SubjectId)
            changes.Add("subject → " + (subjectName ?? "none"));
        if (group.TermId != input.TermId)
            changes.Add("term → " + (termName ?? "none"));
        if (group.Description != input.Description)
            changes.Add("description");
        if (group.StudentCodePrefix != input.CodePrefix || group.StudentCodeStart != input.CodeStart)
            changes.Add("student codes → " + (input.CodeStart is null
                ? "random"
                : input.CodePrefix + input.CodeStart));

        // A new fee only applies to future payments; a new renewal day
        // only moves future renewals. Paid periods that exist stay as is,
        // except when the plan switches between recurring and "for good".
        if (group.BillingInterval != input.BillingInterval)
        {
            var students = await context.GroupMembers
                .Where(member =>
                    member.GroupId == groupId &&
                    member.Role == GroupRole.Student &&
                    member.Status == GroupMemberStatus.Active)
                .ToListAsync();

            foreach (var student in students)
            {
                student.PaidUntilUtc = GroupBilling.ConvertPaidUntil(
                    student.PaidUntilUtc,
                    input.BillingInterval,
                    input.RenewalDay,
                    now);
            }
        }

        group.Name = input.Name;
        group.Description = input.Description;
        group.SubjectId = input.SubjectId;
        group.TermId = input.TermId;
        group.JoinFeeEgp = input.JoinFeeEgp;
        group.BillingInterval = input.BillingInterval;
        group.RenewalDay = input.RenewalDay;
        group.StudentCodePrefix = input.CodePrefix;
        group.StudentCodeStart = input.CodeStart;
        group.UpdatedAtUtc = now;

        if (changes.Count > 0)
        {
            WorkspaceAudit.Add(context, group.WorkspaceId, user, "group.update", "Group",
                Id(group.Id), group.Name, string.Join("; ", changes));
        }

        if (input.AssistantUserIds is { } assistants)
        {
            await SyncAssistantsAsync(context, user, group, assistants, now);
        }

        // MinStudentsForPayout is left alone: only platform admins change it.
        await context.SaveChangesAsync();

        return await GetGroupAsync(user, groupId);
    }

    // An archived group is closed to its members and hidden from the
    // pickers. Its lessons, homework and grades are kept.
    public async Task<GroupDetails?> SetArchivedAsync(
        ClaimsPrincipal user,
        int groupId,
        bool archived)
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

        await ArchiveAsync(context, user, group, archived);
        await context.SaveChangesAsync();

        return await GetGroupAsync(user, groupId);
    }

    // Shared with an organization closing a teacher's group. The caller has
    // checked the actor's right and saves.
    public static async Task ArchiveAsync(
        ApplicationDbContext context, ClaimsPrincipal actor, Group group, bool archived)
    {
        if (group.IsArchived != archived)
        {
            WorkspaceAudit.Add(context, group.WorkspaceId, actor,
                archived ? "group.archive" : "group.restore", "Group", Id(group.Id), group.Name);
        }

        if (group.IsArchived && !archived)
        {
            await DropAssistantsNowElsewhereAsync(context, actor, group);
        }

        if (archived)
        {
            await CloseRequestsAsync(context, group.Id, PriceRequestStatus.Cancelled, DateTime.UtcNow);
        }

        group.IsArchived = archived;
        group.UpdatedAtUtc = DateTime.UtcNow;
    }

    // Changes only what a group costs, with the same audit line as the
    // settings form. Used when a teacher accepts their organization's
    // request. The caller has checked the actor's right and saves.
    public static void ApplyFee(
        ApplicationDbContext context, ClaimsPrincipal actor, Group group, decimal fee)
    {
        if (group.JoinFeeEgp == fee) return;

        WorkspaceAudit.Add(context, group.WorkspaceId, actor, "group.update", "Group",
            Id(group.Id), group.Name,
            PlanChange(group.BillingInterval, group.JoinFeeEgp, group.BillingInterval, fee));
        group.JoinFeeEgp = fee;
        group.UpdatedAtUtc = DateTime.UtcNow;
    }

    private static string PlanChange(
        BillingInterval oldPlan, decimal oldFee, BillingInterval plan, decimal fee) =>
        $"plan {BillingCycle.PriceText(oldPlan, oldFee)} → {BillingCycle.PriceText(plan, fee)}";

    // An organization's open request ends when the group it is about, or
    // its price, changes some other way.
    internal static async Task CloseRequestsAsync(
        ApplicationDbContext context, int groupId, PriceRequestStatus status, DateTime now)
    {
        var open = await context.GroupPriceRequests
            .Where(request => request.GroupId == groupId &&
                              request.Status == PriceRequestStatus.Pending)
            .ToListAsync();

        foreach (var request in open)
        {
            request.Status = status;
            request.AnsweredAtUtc = now;
        }
    }

    // While a group was archived, its assistants may have moved to another
    // teacher of the organization; they don't come back with it.
    private static async Task DropAssistantsNowElsewhereAsync(
        ApplicationDbContext context, ClaimsPrincipal user, Group group)
    {
        var rows = await context.GroupMembers
            .Where(member => member.GroupId == group.Id &&
                             member.Role == GroupRole.Assistant &&
                             member.Status == GroupMemberStatus.Active)
            .ToListAsync();

        foreach (var row in rows)
        {
            if (await OrganizationAccess.AssistantProblemAsync(context, group.WorkspaceId, row.UserId) is null)
            {
                continue;
            }

            row.Status = GroupMemberStatus.Removed;
            row.LeftAtUtc = DateTime.UtcNow;

            WorkspaceAudit.Add(context, group.WorkspaceId, user, "staff.unassign", "Member",
                row.UserId, await NameOfAsync(context, row.UserId), group.Name);
        }
    }

    // Group settings → "Copy materials to a new group" (the owner only): for the
    // same course in another term or year. The new group gets the subject,
    // description and price, and a copy of every open lesson with its files.
    // Quizzes, homework, sessions, members and dates are not copied. The files
    // themselves are shared, not duplicated (see MaterialService.DeleteAsync).
    public async Task<GroupDetails?> CopyGroupAsync(
        ClaimsPrincipal user,
        int groupId,
        CopyGroupRequest request)
    {
        var userId = GetUserId(user);
        var name = request.Name?.Trim() ?? string.Empty;

        if (name.Length == 0)
            throw new ValidationException("Group name is required.");
        if (name.Length > 100)
            throw new ValidationException("Group name cannot exceed 100 characters.");

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var source = await context.Groups
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == groupId);

        if (source is null)
        {
            return null;
        }

        if (source.OwnerUserId != userId ||
            await OrganizationAccess.IsClosedAsync(context, source.WorkspaceId))
        {
            throw new UnauthorizedAccessException();
        }

        string? termName = null;

        if (request.TermId is { } termId)
        {
            termName = await context.AcademicTerms
                .Where(term => term.Id == termId &&
                    term.WorkspaceId == source.WorkspaceId &&
                    !term.IsArchived)
                .Select(term => term.Name)
                .FirstOrDefaultAsync()
                ?? throw new ValidationException("Choose a term from this workspace.");
        }

        var lessons = await context.Lessons
            .AsNoTracking()
            .Where(lesson => lesson.GroupId == groupId && !lesson.IsArchived)
            .OrderBy(lesson => lesson.Id)
            .Select(lesson => new
            {
                lesson.Title,
                lesson.Summary,
                lesson.PriceEgp,
                Materials = lesson.Materials
                    .OrderBy(material => material.Id)
                    .Select(material => new
                    {
                        material.Title,
                        material.FileName,
                        material.ContentType,
                        material.SizeBytes,
                        material.StoredFileName,
                        material.DurationSeconds,
                        material.IsPublished,
                        material.PublishedAtUtc
                    })
                    .ToList()
            })
            .ToListAsync();

        var now = DateTime.UtcNow;

        var group = new Group
        {
            WorkspaceId = source.WorkspaceId,
            OwnerUserId = userId,
            Name = name,
            Description = source.Description,
            SubjectId = source.SubjectId,
            TermId = request.TermId,
            JoinFeeEgp = source.JoinFeeEgp,
            BillingInterval = source.BillingInterval,
            RenewalDay = source.RenewalDay,
            StudentCodePrefix = source.StudentCodePrefix,
            StudentCodeStart = source.StudentCodeStart,
            MinStudentsForPayout = GroupPricing.DefaultMinStudents,
            JoinToken = GroupBilling.NewJoinToken()
        };

        group.Members.Add(new GroupMember
        {
            UserId = userId,
            Role = GroupRole.Teacher,
            Status = GroupMemberStatus.Active
        });

        context.Groups.Add(group);

        foreach (var lesson in lessons)
        {
            var copy = new Lesson
            {
                WorkspaceId = source.WorkspaceId,
                Group = group,
                Title = lesson.Title,
                Summary = lesson.Summary,
                PriceEgp = lesson.PriceEgp
            };

            foreach (var material in lesson.Materials)
            {
                copy.Materials.Add(new LessonMaterial
                {
                    WorkspaceId = source.WorkspaceId,
                    Title = material.Title,
                    FileName = material.FileName,
                    ContentType = material.ContentType,
                    SizeBytes = material.SizeBytes,
                    StoredFileName = material.StoredFileName,
                    DurationSeconds = material.DurationSeconds,
                    IsPublished = material.IsPublished,
                    // Kept as it was, so the copy is not announced as new.
                    PublishedAtUtc = material.IsPublished ? material.PublishedAtUtc ?? now : null,
                    UploadedAtUtc = now,
                    UploadedByUserId = userId
                });
            }

            context.Lessons.Add(copy);
        }

        await using var transaction = await context.Database.BeginTransactionAsync();
        await context.SaveChangesAsync();

        WorkspaceAudit.Add(context, source.WorkspaceId, user, "group.copy", "Group",
            Id(group.Id), group.Name,
            Join($"copied from {source.Name}",
                $"{lessons.Count} lesson(s)",
                $"{lessons.Sum(lesson => lesson.Materials.Count)} file(s)",
                termName is null ? null : "term " + termName));

        await context.SaveChangesAsync();
        await AddWorkspaceAssistantsAsync(context, source.WorkspaceId, group.Id);
        await transaction.CommitAsync();

        return await GetGroupAsync(user, group.Id);
    }

    // G6 Members. Filter: all, teacher, assistant, student, banned.
    // Only staff see banned members and email addresses.
    public async Task<List<GroupMemberItem>?> GetMembersAsync(
        ClaimsPrincipal user,
        int groupId,
        string? filter,
        string? search)
    {
        var userId = GetUserId(user);

        search = search?.Trim();

        if (search?.Length > 100)
        {
            throw new ValidationException(
                "Search text cannot exceed 100 characters.");
        }

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var viewer = await FindViewerAsync(context, groupId, userId);

        if (viewer is null)
        {
            return null;
        }

        var isStaff = GroupAccess.IsStaff(viewer.Role);

        // A student whose subscription ended is locked out of the group
        // until they pay; the page shows the payment prompt instead.
        if (GroupBilling.IsLapsed(viewer.Role, viewer.PaidUntilUtc, DateTime.UtcNow))
        {
            return [];
        }

        filter = (filter ?? "all").Trim().ToLowerInvariant();

        if (filter == "banned" && !isStaff)
        {
            filter = "all";
        }

        var status = filter == "banned"
            ? GroupMemberStatus.Banned
            : GroupMemberStatus.Active;

        var query = context.GroupMembers
            .AsNoTracking()
            .Where(member =>
                member.GroupId == groupId &&
                member.Status == status);

        // A student sees the teachers and assistants, and themselves, never
        // the other students of the group.
        if (!isStaff)
        {
            query = query.Where(member => member.Role != GroupRole.Student || member.UserId == userId);
        }

        query = filter switch
        {
            "teacher" => query.Where(member => member.Role == GroupRole.Teacher),
            "assistant" => query.Where(member => member.Role == GroupRole.Assistant),
            "student" => query.Where(member => member.Role == GroupRole.Student),
            _ => query
        };

        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(member =>
                member.User.FullName.Contains(search) ||
                (isStaff && member.User.Email != null &&
                 member.User.Email.Contains(search)));
        }

        var rows = await query
            .OrderBy(member => member.Role)
            .ThenBy(member => member.User.FullName)
            .Take(300)
            .Select(member => new GroupMemberItem
            {
                UserId = member.UserId,
                Name = member.User.FullName,
                Email = isStaff ? member.User.Email : null,
                Role = member.Role,
                Status = member.Status,
                JoinedAtUtc = member.JoinedAtUtc,
                PaidUntilUtc = isStaff && member.Role == GroupRole.Student
                    ? member.PaidUntilUtc
                    : null
            })
            .ToListAsync();

        foreach (var row in rows)
        {
            if (row.PaidUntilUtc is { } paid)
            {
                row.PaidUntilUtc = DateTime.SpecifyKind(paid, DateTimeKind.Utc);
            }

            row.CanManage = isStaff && (viewer.Role == GroupRole.Teacher || viewer.ManageStudents) && GroupAccess.CanManage(
                viewer.Role,
                userId,
                row.Role,
                row.UserId);

            if (string.IsNullOrWhiteSpace(row.Name))
            {
                row.Name = row.Email ?? "Member";
            }
        }

        if (isStaff && (viewer.Role == GroupRole.Teacher || viewer.ManageStudents))
        {
            await FillCashAsync(context, groupId, rows);
        }

        return rows;
    }

    private static async Task FillCashAsync(ApplicationDbContext context, int groupId, List<GroupMemberItem> rows)
    {
        var group = await context.Groups.AsNoTracking().Include(item => item.Workspace)
            .FirstAsync(item => item.Id == groupId);

        var cash = (await context.GroupPayments.AsNoTracking()
                .Where(p => p.GroupId == groupId && p.Status == GroupPaymentStatus.Paid && p.CashRecordedByUserId != null)
                .OrderBy(p => p.Id)
                .Select(p => new { p.StudentUserId, p.AmountEgp })
                .ToListAsync())
            .GroupBy(p => p.StudentUserId)
            .ToDictionary(g => g.Key, g => g.Last().AmountEgp);

        var now = DateTime.UtcNow;

        foreach (var row in rows.Where(r => r.Role == GroupRole.Student && r.Status == GroupMemberStatus.Active))
        {
            row.LastCashEgp = cash.TryGetValue(row.UserId, out var amount) ? amount : null;
            row.CanRecordCash = TakesCash(group);
            row.CashCoversUntilUtc = CashPeriod(group, row.PaidUntilUtc, now).End;
        }
    }

    // An organization collects its own money, so its groups record no cash.
    private static bool TakesCash(Group group) =>
        !group.IsArchived && group.SuspendedAtUtc is null && group.Workspace.OrganizationId is null;

    // The time one more payment covers, the same as an online renewal.
    private static (DateTime Start, DateTime End) CashPeriod(Group group, DateTime? paidUntilUtc, DateTime nowUtc)
    {
        var start = paidUntilUtc is { } until && until > nowUtc
            ? DateTime.SpecifyKind(until, DateTimeKind.Utc)
            : nowUtc;

        return (start, BillingCycle.IsForever(start) ? start : GroupBilling.PeriodEndAfter(group, start));
    }

    // Staff who manage the students note that one of them paid in cash. The
    // student is covered as if they had paid online, and the platform fee on
    // the amount is taken from the teacher's online money.
    public async Task<bool> RecordCashAsync(
        ClaimsPrincipal user,
        int groupId,
        string studentUserId,
        decimal amountEgp)
    {
        var userId = GetUserId(user);
        amountEgp = Math.Round(amountEgp, 2);

        if (amountEgp <= 0 || amountEgp > CashRules.MaxAmountEgp)
        {
            throw new ValidationException("Enter the amount the student paid.");
        }

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var viewer = await FindViewerAsync(context, groupId, userId);

        if (viewer is null)
        {
            return false;
        }

        if ((viewer.Role == GroupRole.Assistant && !viewer.ManageStudents) || !GroupAccess.IsStaff(viewer.Role))
        {
            throw new UnauthorizedAccessException();
        }

        var group = await context.Groups.Include(item => item.Workspace)
            .FirstAsync(item => item.Id == groupId);

        if (!TakesCash(group))
        {
            throw new ValidationException("This group does not record cash payments.");
        }

        var member = await context.GroupMembers.FirstOrDefaultAsync(m =>
            m.GroupId == groupId && m.UserId == studentUserId &&
            m.Role == GroupRole.Student && m.Status == GroupMemberStatus.Active);

        if (member is null)
        {
            return false;
        }

        var now = DateTime.UtcNow;
        var recently = now.AddMinutes(-2);

        // A double tap on a slow phone must not count the money twice.
        if (await context.GroupPayments.AnyAsync(p =>
                p.GroupId == groupId && p.StudentUserId == studentUserId &&
                p.CashRecordedByUserId != null && p.Status == GroupPaymentStatus.Paid &&
                p.CreatedAtUtc > recently))
        {
            throw new ValidationException("A cash payment for this student was just recorded.");
        }

        var period = CashPeriod(group, member.PaidUntilUtc, now);
        var percent = await PlatformFees.PercentForAsync(context, group.WorkspaceId);

        context.GroupPayments.Add(new GroupPayment
        {
            GroupId = groupId,
            StudentUserId = studentUserId,
            PaidByUserId = studentUserId,
            CashRecordedByUserId = userId,
            Kind = GroupPaymentKind.Renewal,
            Status = GroupPaymentStatus.Paid,
            AmountEgp = amountEgp,
            PlatformFeeEgp = PlatformFees.FeeFor(amountEgp, percent),
            PeriodStartUtc = period.Start,
            PeriodEndUtc = period.End,
            CreatedAtUtc = now,
            PaidAtUtc = now
        });

        member.PaidUntilUtc = period.End;
        await context.SaveChangesAsync();
        return true;
    }

    // The teacher takes back the newest cash entry of a student: the fee goes
    // away and the time it gave is removed.
    public async Task<bool> RemoveCashAsync(
        ClaimsPrincipal user,
        int groupId,
        string studentUserId)
    {
        var userId = GetUserId(user);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var viewer = await FindViewerAsync(context, groupId, userId);

        if (viewer is null)
        {
            return false;
        }

        if (viewer.Role != GroupRole.Teacher)
        {
            throw new UnauthorizedAccessException();
        }

        var payment = await context.GroupPayments
            .Where(p => p.GroupId == groupId && p.StudentUserId == studentUserId &&
                        p.CashRecordedByUserId != null && p.Status == GroupPaymentStatus.Paid)
            .OrderByDescending(p => p.Id)
            .FirstOrDefaultAsync();

        if (payment is null)
        {
            return false;
        }

        payment.Status = GroupPaymentStatus.Failed;
        payment.FailureReason = "Cash entry removed by the teacher.";

        var member = await context.GroupMembers.FirstOrDefaultAsync(m =>
            m.GroupId == groupId && m.UserId == studentUserId);

        // Only when nothing was paid on top of it since.
        if (member is not null && member.PaidUntilUtc == payment.PeriodEndUtc)
        {
            member.PaidUntilUtc = payment.PeriodStartUtc;
        }

        await context.SaveChangesAsync();
        return true;
    }

    // Workspace students with a login who are not in the group yet.
    public async Task<List<GroupCandidate>?> GetCandidatesAsync(
        ClaimsPrincipal user,
        int groupId)
    {
        var userId = GetUserId(user);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var viewer = await FindViewerAsync(context, groupId, userId);

        if (viewer is null)
        {
            return null;
        }

        if ((viewer.Role == GroupRole.Assistant && !viewer.ManageStudents) || !GroupAccess.IsStaff(viewer.Role))
        {
            throw new UnauthorizedAccessException();
        }

        var workspaceId = await context.Groups
            .Where(group => group.Id == groupId)
            .Select(group => group.WorkspaceId)
            .FirstAsync();

        return await context.Students
            .AsNoTracking()
            .Where(student =>
                student.WorkspaceId == workspaceId &&
                !student.IsArchived &&
                student.UserId != null &&
                !context.GroupMembers.Any(member =>
                    member.GroupId == groupId &&
                    member.UserId == student.UserId &&
                    (member.Status == GroupMemberStatus.Active ||
                     member.Status == GroupMemberStatus.Banned)))
            .OrderBy(student => student.FullName)
            .Select(student => new GroupCandidate
            {
                UserId = student.UserId!,
                Name = student.FullName,
                StudentCode = student.StudentCode
            })
            .ToListAsync();
    }

    // Staff add Students. Only the Teacher adds Assistants.
    // A removed member comes back; a banned member must be unbanned first.
    public async Task<bool> AddMemberAsync(
        ClaimsPrincipal user,
        int groupId,
        AddGroupMemberRequest request)
    {
        var userId = GetUserId(user);

        Validator.ValidateObject(
            request,
            new ValidationContext(request),
            validateAllProperties: true);

        if (request.Role is not (GroupRole.Student or GroupRole.Assistant))
        {
            throw new ValidationException(
                "A member can be added as a Student or an Assistant.");
        }

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var viewer = await FindViewerAsync(context, groupId, userId);

        if (viewer is null)
        {
            return false;
        }

        if ((viewer.Role == GroupRole.Assistant && !viewer.ManageStudents) || !GroupAccess.IsStaff(viewer.Role) ||
            (request.Role == GroupRole.Assistant &&
             viewer.Role != GroupRole.Teacher))
        {
            throw new UnauthorizedAccessException();
        }

        var group = await context.Groups
            .FirstAsync(item => item.Id == groupId);

        if (group.IsArchived)
        {
            throw new ValidationException("This group is archived.");
        }

        var targetId = await ResolveTargetAsync(
            context,
            group.WorkspaceId,
            request);

        if (targetId == userId)
        {
            throw new ValidationException("You are already in this group.");
        }

        var existing = await context.GroupMembers
            .FirstOrDefaultAsync(member =>
                member.GroupId == groupId &&
                member.UserId == targetId);

        // A student the teacher adds by hand is covered until the next
        // renewal day, then pays like everyone else (for good in one-time
        // and per-lesson groups). Assistants don't pay.
        var now = DateTime.UtcNow;

        DateTime? paidUntil = request.Role == GroupRole.Student
            ? GroupBilling.PeriodEndAfter(group, now)
            : null;

        if (existing is null)
        {
            context.GroupMembers.Add(new GroupMember
            {
                GroupId = groupId,
                UserId = targetId,
                Role = request.Role,
                Status = GroupMemberStatus.Active,
                PaidUntilUtc = paidUntil
            });
        }
        else
        {
            switch (existing.Status)
            {
                case GroupMemberStatus.Active:
                    throw new ValidationException(
                        "This person is already a member of the group.");

                case GroupMemberStatus.Banned:
                    throw new ValidationException(
                        "This person is banned from the group. Unban them first.");

                default:
                    existing.Role = request.Role;
                    existing.Status = GroupMemberStatus.Active;
                    existing.JoinedAtUtc = now;
                    existing.LeftAtUtc = null;
                    existing.PaidUntilUtc = paidUntil;
                    break;
            }
        }

        WorkspaceAudit.Add(context, group.WorkspaceId, user,
            request.Role == GroupRole.Assistant ? "staff.assign" : "member.add",
            "Member", targetId, await NameOfAsync(context, targetId),
            $"{request.Role} in {group.Name}");

        await context.SaveChangesAsync();

        return true;
    }

    // Groups a student of this group can be moved to: the other open
    // groups of the same workspace where the viewer is teacher or
    // assistant. Null when the viewer is not staff of this group.
    public async Task<List<GroupOption>?> GetTransferTargetsAsync(
        ClaimsPrincipal user,
        int groupId)
    {
        var userId = GetUserId(user);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var source = await FindStaffGroupAsync(context, groupId, userId);

        if (source is null)
        {
            return null;
        }

        return await context.GroupMembers
            .AsNoTracking()
            .Where(member =>
                member.UserId == userId &&
                member.Status == GroupMemberStatus.Active &&
                (member.Role == GroupRole.Teacher ||
                 (member.Role == GroupRole.Assistant && member.ManageStudents)) &&
                member.GroupId != groupId &&
                member.Group.WorkspaceId == source.WorkspaceId &&
                !member.Group.IsArchived)
            .OrderBy(member => member.Group.Name)
            .Select(member => new GroupOption
            {
                Id = member.GroupId,
                Name = member.Group.Name
            })
            .ToListAsync();
    }

    // Moves an active student from this group to another one. Only a
    // teacher or assistant of BOTH groups can do it. The student keeps the
    // period they already paid for and renews in the new group when it
    // ends. Both changes are saved together.
    public async Task<bool> TransferStudentAsync(
        ClaimsPrincipal user,
        int groupId,
        string studentUserId,
        TransferMemberRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var userId = GetUserId(user);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var source = await FindStaffGroupAsync(context, groupId, userId);

        if (source is null)
        {
            return false;
        }

        if (request.TargetGroupId == groupId)
        {
            throw new ValidationException(
                "The student is already in this group.");
        }

        var target = await FindStaffGroupAsync(
            context,
            request.TargetGroupId,
            userId);

        // Not staff there, a different workspace or an archived group all
        // look the same: the group is not on the list.
        if (target is null ||
            target.WorkspaceId != source.WorkspaceId ||
            target.IsArchived)
        {
            throw new ValidationException(
                "You can only move students to another open group you teach or assist.");
        }

        var from = await context.GroupMembers
            .FirstOrDefaultAsync(member =>
                member.GroupId == groupId &&
                member.UserId == studentUserId &&
                member.Role == GroupRole.Student &&
                member.Status == GroupMemberStatus.Active);

        if (from is null)
        {
            throw new ValidationException(
                "Only active students can be moved to another group.");
        }

        var to = await context.GroupMembers
            .FirstOrDefaultAsync(member =>
                member.GroupId == request.TargetGroupId &&
                member.UserId == studentUserId);

        var now = DateTime.UtcNow;

        // The time already paid for, or a later one left over from an
        // earlier stay in the new group, fitted to the new group's plan.
        var paidUntil = GroupBilling.ConvertPaidUntil(
            Later(from.PaidUntilUtc, to?.PaidUntilUtc),
            target.BillingInterval,
            target.RenewalDay,
            now);

        if (to is null)
        {
            context.GroupMembers.Add(new GroupMember
            {
                GroupId = request.TargetGroupId,
                UserId = studentUserId,
                Role = GroupRole.Student,
                Status = GroupMemberStatus.Active,
                JoinedAtUtc = now,
                PaidUntilUtc = paidUntil
            });
        }
        else
        {
            switch (to.Status)
            {
                case GroupMemberStatus.Active:
                    throw new ValidationException(
                        "This student is already a member of that group.");

                case GroupMemberStatus.Banned:
                    throw new ValidationException(
                        "This student is banned from that group. Unban them there first.");

                default:
                    to.Role = GroupRole.Student;
                    to.Status = GroupMemberStatus.Active;
                    to.JoinedAtUtc = now;
                    to.LeftAtUtc = null;
                    to.PaidUntilUtc = paidUntil;
                    break;
            }
        }

        // Out of the old group. The paid period moved with them, so it is
        // cleared here and cannot be used twice.
        from.Status = GroupMemberStatus.Removed;
        from.LeftAtUtc = now;
        from.PaidUntilUtc = null;

        WorkspaceAudit.Add(context, source.WorkspaceId, user, "member.transfer", "Member",
            studentUserId, await NameOfAsync(context, studentUserId),
            $"{source.Name} → {target.Name}");

        await context.SaveChangesAsync();

        return true;
    }

    private static DateTime? Later(DateTime? first, DateTime? second) =>
        first is null ? second
        : second is null ? first
        : first > second ? first : second;

    // The group, when the user is an active teacher or assistant of it
    // and it is open. Null otherwise.
    private static async Task<Group?> FindStaffGroupAsync(
        ApplicationDbContext context,
        int groupId,
        string userId)
    {
        return await context.Groups
            .AsNoTracking()
            .FirstOrDefaultAsync(group =>
                group.Id == groupId &&
                !group.IsArchived &&
                (group.Workspace.OrganizationId == null || group.Workspace.IsActive) &&
                group.Members.Any(member =>
                    member.UserId == userId &&
                    member.Status == GroupMemberStatus.Active &&
                    (member.Role == GroupRole.Teacher ||
                     (member.Role == GroupRole.Assistant && member.ManageStudents))));
    }

    // Make or remove an assistant, remove, ban or unban a member.
    // Returns false when the action is not allowed for this pair.
    public async Task<bool> ApplyActionAsync(
        ClaimsPrincipal user,
        int groupId,
        string targetUserId,
        GroupMemberAction action)
    {
        var userId = GetUserId(user);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var groupInfo = await context.Groups
            .Where(group => group.Id == groupId)
            .Select(group => new { group.IsArchived, group.WorkspaceId, group.Name })
            .FirstOrDefaultAsync();

        if (groupInfo is null || groupInfo.IsArchived ||
            await OrganizationAccess.IsClosedAsync(context, groupInfo.WorkspaceId))
        {
            return false;
        }

        var rows = await context.GroupMembers
            .Where(member =>
                member.GroupId == groupId &&
                (member.UserId == userId || member.UserId == targetUserId))
            .ToListAsync();

        var actor = rows.FirstOrDefault(member =>
            member.UserId == userId &&
            member.Status == GroupMemberStatus.Active);

        var target = rows.FirstOrDefault(member =>
            member.UserId == targetUserId);

        if (actor is null || target is null || userId == targetUserId ||
            (actor.Role == GroupRole.Assistant && !actor.ManageStudents))
        {
            return false;
        }

        switch (action)
        {
            // Only the Teacher promotes or demotes, and only active members.
            case GroupMemberAction.MakeAssistant:
            case GroupMemberAction.RemoveAssistant:
                if (actor.Role != GroupRole.Teacher ||
                    target.Role == GroupRole.Teacher ||
                    target.Status != GroupMemberStatus.Active)
                {
                    return false;
                }

                if (action == GroupMemberAction.MakeAssistant)
                {
                    await OrganizationAccess.EnsureAssistantAllowedAsync(
                        context, groupInfo.WorkspaceId, targetUserId);
                }

                target.Role = action == GroupMemberAction.MakeAssistant
                    ? GroupRole.Assistant
                    : GroupRole.Student;
                break;

            case GroupMemberAction.Remove:
            case GroupMemberAction.Ban:
                if (!GroupAccess.CanManage(
                        actor.Role,
                        userId,
                        target.Role,
                        targetUserId))
                {
                    return false;
                }

                // Removing a banned member would quietly lift the ban.
                if (action == GroupMemberAction.Remove &&
                    target.Status != GroupMemberStatus.Active)
                {
                    return false;
                }

                if (target.Status == GroupMemberStatus.Active)
                {
                    target.LeftAtUtc = DateTime.UtcNow;
                }

                target.Status = action == GroupMemberAction.Ban
                    ? GroupMemberStatus.Banned
                    : GroupMemberStatus.Removed;
                break;

            case GroupMemberAction.Unban:
                if (!GroupAccess.IsStaff(actor.Role) ||
                    target.Status != GroupMemberStatus.Banned)
                {
                    return false;
                }

                target.Status = GroupMemberStatus.Active;
                target.LeftAtUtc = null;
                break;

            default:
                return false;
        }

        var auditAction = (action, target.Role) switch
        {
            (GroupMemberAction.Remove, GroupRole.Assistant) => "staff.unassign",
            (GroupMemberAction.MakeAssistant, _) => "member.make-assistant",
            (GroupMemberAction.RemoveAssistant, _) => "member.remove-assistant",
            (GroupMemberAction.Remove, _) => "member.remove",
            (GroupMemberAction.Ban, _) => "member.ban",
            _ => "member.unban"
        };

        WorkspaceAudit.Add(context, groupInfo.WorkspaceId, user, auditAction, "Member",
            targetUserId, await NameOfAsync(context, targetUserId), groupInfo.Name);

        await context.SaveChangesAsync();

        return true;
    }

    // G3 Classroom. Staff see drafts; students see published work only.
    public async Task<ClassroomResponse?> GetClassroomAsync(
        ClaimsPrincipal user,
        int groupId)
    {
        var userId = GetUserId(user);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var viewer = await FindViewerAsync(context, groupId, userId);

        if (viewer is null)
        {
            return null;
        }

        var isStaff = GroupAccess.IsStaff(viewer.Role);

        // A student whose paid period ended sees an empty classroom until
        // they renew. The page shows the renew button instead.
        if (GroupBilling.IsLapsed(
                viewer.Role,
                viewer.PaidUntilUtc,
                DateTime.UtcNow))
        {
            return new ClassroomResponse();
        }

        var groupInfo = await context.Groups
            .Where(group => group.Id == groupId)
            .Select(group => new
            {
                group.WorkspaceId,
                group.Workspace.OrganizationId,
                group.OwnerUserId,
                Suspended = group.SuspendedAtUtc != null,
                group.BillingInterval,
                group.JoinFeeEgp
            })
            .FirstAsync();

        // A suspended group is closed to its students; staff still see it.
        if (groupInfo.Suspended && !isStaff)
        {
            return new ClassroomResponse();
        }

        var workspaceId = groupInfo.WorkspaceId;

        var lessonRows = await context.Lessons
            .AsNoTracking()
            .Where(lesson =>
                lesson.GroupId == groupId &&
                lesson.WorkspaceId == workspaceId &&
                !lesson.IsArchived)
            .OrderByDescending(lesson => lesson.CreatedAtUtc)
            .ThenByDescending(lesson => lesson.Id)
            .Select(lesson => new
            {
                Item = new ClassroomLesson
                {
                    Id = lesson.Id,
                    Title = lesson.Title,
                    Summary = lesson.Summary,
                    CreatedAtUtc = lesson.CreatedAtUtc,
                    MaterialCount = lesson.Materials.Count(material =>
                        isStaff || material.IsPublished),
                    BuyerCount = !isStaff ? 0 : context.GroupPayments
                        .Where(payment =>
                            payment.LessonId == lesson.Id &&
                            payment.Kind == GroupPaymentKind.Lesson &&
                            payment.Status == GroupPaymentStatus.Paid)
                        .Select(payment => payment.StudentUserId)
                        .Distinct()
                        .Count()
                },
                lesson.PriceEgp
            })
            .ToListAsync();

        List<int> bought = isStaff
            ? []
            : await GroupBilling.BoughtLessonIdsAsync(
                context,
                userId,
                lessonRows.Select(row => row.Item.Id));

        var lessons = lessonRows.Select(row =>
        {
            row.Item.PriceEgp = LessonPricing.EffectivePrice(
                row.PriceEgp,
                groupInfo.BillingInterval,
                groupInfo.JoinFeeEgp);
            row.Item.IsUnlocked = isStaff ||
                row.Item.PriceEgp <= 0 ||
                bought.Contains(row.Item.Id);
            return row.Item;
        }).ToList();

        // A session in progress still shows; one that has ended is not "upcoming".
        var from = DateTime.UtcNow;

        var sessions = await context.ClassSessions
            .AsNoTracking()
            .Where(session =>
                session.GroupId == groupId &&
                session.WorkspaceId == workspaceId &&
                session.AttendanceForLessonId == null &&
                session.EndsAtUtc >= from &&
                (isStaff || session.Status == SessionStatus.Scheduled))
            .OrderBy(session => session.StartsAtUtc)
            .Take(20)
            .Select(session => new ClassroomSession
            {
                ZoneId = session.Workspace.TimeZoneId,
                Id = session.Id,
                Title = session.Title,
                StartsAtUtc = session.StartsAtUtc,
                EndsAtUtc = session.EndsAtUtc,
                Location = session.Location,
                IsCancelled = session.Status == SessionStatus.Cancelled
            })
            .ToListAsync();

        var assignments = await context.Assignments
            .AsNoTracking()
            .Where(assignment =>
                assignment.GroupId == groupId &&
                assignment.WorkspaceId == workspaceId &&
                !assignment.IsArchived &&
                (isStaff || assignment.IsPublished))
            .OrderBy(assignment => assignment.DueAtUtc)
            .Select(assignment => new ClassroomAssignment
            {
                Id = assignment.Id,
                Title = assignment.Title,
                DueAtUtc = assignment.DueAtUtc,
                MaxScore = assignment.MaxScore,
                IsPublished = assignment.IsPublished
            })
            .ToListAsync();

        var quizzes = await context.Quizzes
            .AsNoTracking()
            .Where(quiz =>
                quiz.GroupId == groupId &&
                quiz.WorkspaceId == workspaceId &&
                !quiz.IsArchived &&
                (isStaff || quiz.IsPublished))
            .OrderBy(quiz => quiz.AvailableFromUtc)
            .Select(quiz => new ClassroomQuiz
            {
                Id = quiz.Id,
                Title = quiz.Title,
                AvailableFromUtc = quiz.AvailableFromUtc,
                AvailableUntilUtc = quiz.AvailableUntilUtc,
                IsPublished = quiz.IsPublished
            })
            .ToListAsync();

        // This group's announcements plus the ones sent to all groups.
        var announcements = await context.Announcements
            .AsNoTracking()
            .Where(item =>
                item.WorkspaceId == workspaceId &&
                !item.IsArchived &&
                item.IsPublished &&
                (item.GroupId == groupId || item.GroupId == null))
            .OrderByDescending(item => item.PublishedAtUtc)
            .Take(10)
            .Select(item => new ClassroomAnnouncement
            {
                Id = item.Id,
                Key = "a-" + item.Id,
                Title = item.Title,
                Body = item.Body,
                IsForThisGroup = item.GroupId == groupId,
                PublishedAtUtc = item.PublishedAtUtc
            })
            .ToListAsync();

        // An organization's teacher's group also shows the organization's
        // announcements that reach it and this viewer.
        if (groupInfo.OrganizationId is { } organizationId)
        {
            var readable = await OrganizationAnnouncementService.CanReadQueryAsync(context, userId);
            var notices = await readable
                .Where(item => item.OrganizationId == organizationId &&
                               (item.TargetGroupId == null || item.TargetGroupId == groupId) &&
                               (item.TargetTeacherUserId == null || item.TargetTeacherUserId == groupInfo.OwnerUserId))
                .OrderByDescending(item => item.PublishedAtUtc)
                .Take(10)
                .Select(item => new ClassroomAnnouncement
                {
                    Id = item.Id,
                    Key = "o-" + item.Id,
                    Title = item.Title,
                    Body = item.Body,
                    Organization = item.Organization.Name,
                    IsForThisGroup = item.TargetGroupId == groupId,
                    PublishedAtUtc = item.PublishedAtUtc
                })
                .ToListAsync();

            announcements = announcements.Concat(notices)
                .OrderByDescending(item => item.PublishedAtUtc)
                .Take(10)
                .ToList();
        }

        return new ClassroomResponse
        {
            Lessons = lessons,
            UpcomingSessions = sessions,
            Assignments = assignments,
            Quizzes = quizzes,
            Announcements = announcements
        };
    }

    // The viewer's active membership. The owner always gets in, even
    // when the group is archived; other members only while it is open.
    private static async Task<GroupMember?> FindViewerAsync(
        ApplicationDbContext context,
        int groupId,
        string userId)
    {
        return await context.GroupMembers
            .AsNoTracking()
            .StillOpen()
            .Where(member =>
                member.GroupId == groupId &&
                member.UserId == userId &&
                member.Status == GroupMemberStatus.Active &&
                (!member.Group.IsArchived ||
                 member.Group.OwnerUserId == userId))
            .FirstOrDefaultAsync();
    }

    // Students must have a profile with a login in this workspace.
    // Assistants must hold the Assistant role.
    private static async Task<string> ResolveTargetAsync(
        ApplicationDbContext context,
        int workspaceId,
        AddGroupMemberRequest request)
    {
        var requestedId = request.UserId?.Trim();
        var email = request.Email?.Trim();

        if (string.IsNullOrEmpty(requestedId) && string.IsNullOrEmpty(email))
        {
            throw new ValidationException(
                "Choose a student or enter an email address.");
        }

        var normalizedEmail = email?.ToUpperInvariant();

        // The account the request points at: picked id or typed email.
        var accounts = string.IsNullOrEmpty(requestedId)
            ? context.Users.Where(account =>
                account.NormalizedEmail == normalizedEmail)
            : context.Users.Where(account => account.Id == requestedId);

        if (request.Role == GroupRole.Student)
        {
            var studentUserId = await context.Students
                .Where(student =>
                    student.WorkspaceId == workspaceId &&
                    !student.IsArchived &&
                    student.UserId != null &&
                    accounts.Any(account => account.Id == student.UserId))
                .Select(student => student.UserId)
                .FirstOrDefaultAsync();

            return studentUserId
                ?? throw new ValidationException(
                    "No student with a login was found in your workspace. " +
                    "Link the student profile to an account first.");
        }

        var assistantRoleId = await context.Roles
            .Where(role => role.Name == AppRoles.Assistant)
            .Select(role => role.Id)
            .FirstOrDefaultAsync();

        var assistantId = await accounts
            .Where(account => context.UserRoles.Any(link =>
                link.UserId == account.Id &&
                link.RoleId == assistantRoleId))
            .Select(account => account.Id)
            .FirstOrDefaultAsync();

        if (assistantId is null)
        {
            throw new ValidationException(
                "No account with the Assistant role was found for that email.");
        }

        await OrganizationAccess.EnsureAssistantAllowedAsync(context, workspaceId, assistantId);

        return assistantId;
    }

    private static SaveGroupRequest Normalize(SaveGroupRequest request)
    {
        var input = new SaveGroupRequest
        {
            Name = (request.Name ?? string.Empty).Trim(),
            Description = string.IsNullOrWhiteSpace(request.Description)
                ? null
                : request.Description.Trim(),
            SubjectId = request.SubjectId is > 0 ? request.SubjectId : null,
            TermId = request.TermId is > 0 ? request.TermId : null,
            AssistantUserIds = request.AssistantUserIds?
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => id.Trim())
                .Distinct()
                .ToList(),

            // Whole piastres only; the range check below sees the rounded fee.
            JoinFeeEgp = Math.Round(
                request.JoinFeeEgp,
                2,
                MidpointRounding.AwayFromZero),
            BillingInterval = request.BillingInterval,

            // One-time and per-lesson groups never renew.
            RenewalDay = BillingCycle.IsRecurring(request.BillingInterval)
                ? request.RenewalDay
                : GroupPricing.MinRenewalDay,
            MinStudentsForPayout = request.MinStudentsForPayout,

            // Random codes keep nothing of an unused sequence.
            UseCodeSequence = request.UseCodeSequence,
            CodePrefix = request.UseCodeSequence && !string.IsNullOrWhiteSpace(request.CodePrefix)
                ? request.CodePrefix.Trim().ToUpperInvariant()
                : null,
            CodeStart = request.UseCodeSequence ? request.CodeStart?.Trim() : null
        };

        Validator.ValidateObject(
            input,
            new ValidationContext(input),
            validateAllProperties: true);

        return input;
    }

    // The subject and term must be the workspace's own. An archived one
    // may stay on a group that already has it, but cannot be newly picked.
    // Returns their names for the audit log.
    public static async Task<(string? Subject, string? Term)> CheckCatalogAsync(
        ApplicationDbContext context,
        int workspaceId,
        SaveGroupRequest input,
        Group? current)
    {
        string? subjectName = null;
        string? termName = null;

        if (input.SubjectId is { } subjectId)
        {
            var subject = await context.Subjects
                .AsNoTracking()
                .Where(item => item.Id == subjectId && item.WorkspaceId == workspaceId)
                .Select(item => new { item.Name, item.IsArchived })
                .FirstOrDefaultAsync()
                ?? throw new ValidationException("Choose a subject from your workspace.");

            if (subject.IsArchived && current?.SubjectId != subjectId)
            {
                throw new ValidationException(
                    $"The subject \"{subject.Name}\" is archived. Restore it first.");
            }

            subjectName = subject.Name;
        }

        if (input.TermId is { } termId)
        {
            var term = await context.AcademicTerms
                .AsNoTracking()
                .Where(item => item.Id == termId && item.WorkspaceId == workspaceId)
                .Select(item => new { item.Name, item.IsArchived })
                .FirstOrDefaultAsync()
                ?? throw new ValidationException("Choose a term from your workspace.");

            if (term.IsArchived && current?.TermId != termId)
            {
                throw new ValidationException(
                    $"The term \"{term.Name}\" is archived. Restore it first.");
            }

            termName = term.Name;
        }

        return (subjectName, termName);
    }

    // Makes the group's active assistants exactly the given accounts:
    // adds (or brings back) the missing ones and removes the others. Every
    // account must hold the Assistant role. The caller saves.
    private static async Task SyncAssistantsAsync(
        ApplicationDbContext context,
        ClaimsPrincipal user,
        Group group,
        List<string> wanted,
        DateTime now)
    {
        wanted = wanted.Where(id => id != group.OwnerUserId).Distinct().ToList();

        if (wanted.Count > 50)
        {
            throw new ValidationException("A group can have at most 50 assistants.");
        }

        var rows = await context.GroupMembers
            .Where(member => member.GroupId == group.Id)
            .ToListAsync();

        // Assistants who are already in the group stay as they are; only
        // the new ones must (still) hold the Assistant role.
        var toAdd = wanted
            .Where(id => !rows.Any(member =>
                member.UserId == id &&
                member.Role == GroupRole.Assistant &&
                member.Status == GroupMemberStatus.Active))
            .ToList();

        var assistantRoleId = await context.Roles
            .Where(role => role.Name == AppRoles.Assistant)
            .Select(role => role.Id)
            .FirstOrDefaultAsync();

        var accounts = await context.Users
            .Where(account =>
                toAdd.Contains(account.Id) &&
                context.UserRoles.Any(link =>
                    link.UserId == account.Id &&
                    link.RoleId == assistantRoleId))
            .Select(account => new { account.Id, account.FullName, account.Email })
            .ToListAsync();

        if (accounts.Count != toAdd.Count)
        {
            throw new ValidationException(
                "One of the chosen assistants no longer has the Assistant role. Reload the page.");
        }

        foreach (var account in accounts)
        {
            await OrganizationAccess.EnsureAssistantAllowedAsync(context, group.WorkspaceId, account.Id);
        }

        foreach (var account in accounts)
        {
            var name = string.IsNullOrWhiteSpace(account.FullName) ? account.Email : account.FullName;
            var row = rows.FirstOrDefault(member => member.UserId == account.Id);

            if (row is { Status: GroupMemberStatus.Active })
            {
                throw new ValidationException(
                    $"{name} is a student in this group. Make them an assistant from the Members tab.");
            }

            if (row is { Status: GroupMemberStatus.Banned })
            {
                throw new ValidationException(
                    $"{name} is banned from this group. Unban them first.");
            }

            if (row is null)
            {
                context.GroupMembers.Add(new GroupMember
                {
                    GroupId = group.Id,
                    UserId = account.Id,
                    Role = GroupRole.Assistant,
                    Status = GroupMemberStatus.Active,
                    JoinedAtUtc = now
                });
            }
            else
            {
                row.Role = GroupRole.Assistant;
                row.Status = GroupMemberStatus.Active;
                row.JoinedAtUtc = now;
                row.LeftAtUtc = null;
                row.PaidUntilUtc = null;
            }

            WorkspaceAudit.Add(context, group.WorkspaceId, user, "staff.assign", "Member",
                account.Id, name, $"Assistant in {group.Name}");
        }

        foreach (var row in rows.Where(member =>
                     member.Role == GroupRole.Assistant &&
                     member.Status == GroupMemberStatus.Active &&
                     !wanted.Contains(member.UserId)))
        {
            row.Status = GroupMemberStatus.Removed;
            row.LeftAtUtc = now;

            WorkspaceAudit.Add(context, group.WorkspaceId, user, "staff.unassign", "Member",
                row.UserId, await NameOfAsync(context, row.UserId), group.Name);
        }
    }

    private static async Task<string?> NameOfAsync(ApplicationDbContext context, string userId) =>
        await context.Users
            .Where(account => account.Id == userId)
            .Select(account => string.IsNullOrEmpty(account.FullName) ? account.Email : account.FullName)
            .FirstOrDefaultAsync();

    private static string Id(int id) => id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string Join(params string?[] parts) =>
        string.Join("; ", parts.Where(part => !string.IsNullOrEmpty(part)));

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

    // Same rule as the other services: only the teacher who owns the
    // workspace creates groups and fills the group pickers.
    private static async Task<int> GetTeacherWorkspaceIdAsync(
        ApplicationDbContext context,
        ClaimsPrincipal user)
    {
        var userId = GetUserId(user);

        if (!user.IsInRole(AppRoles.Teacher))
        {
            throw new UnauthorizedAccessException();
        }

        var workspaceId = await context.Workspaces
            .Where(workspace =>
                workspace.IsActive &&
                workspace.OwnerUserId == userId &&
                workspace.Members.Any(member =>
                    member.UserId == userId &&
                    member.IsActive))
            .OrderBy(workspace => workspace.Id)
            .Select(workspace => (int?)workspace.Id)
            .FirstOrDefaultAsync();

        return workspaceId
            ?? throw new UnauthorizedAccessException(
                "No accessible workspace was found.");
    }
}
