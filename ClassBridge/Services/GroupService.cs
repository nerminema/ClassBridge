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

        return await context.GroupMembers
            .AsNoTracking()
            .Where(member =>
                member.UserId == userId &&
                member.Status == GroupMemberStatus.Active &&
                (!member.Group.IsArchived ||
                 member.Group.OwnerUserId == userId))
            .OrderBy(member => member.Group.IsArchived)
            .ThenBy(member => member.Group.Name)
            .Select(member => new GroupCard
            {
                Id = member.GroupId,
                Name = member.Group.Name,
                Description = member.Group.Description,
                Role = member.Role,
                IsArchived = member.Group.IsArchived,
                MemberCount = member.Group.Members.Count(item =>
                    item.Status == GroupMemberStatus.Active)
            })
            .ToListAsync();
    }

    // Active groups of the teacher's workspace, for the group pickers.
    public async Task<List<GroupOption>> GetOptionsAsync(ClaimsPrincipal user)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetTeacherWorkspaceIdAsync(context, user);

        return await context.Groups
            .AsNoTracking()
            .Where(group =>
                group.WorkspaceId == workspaceId &&
                !group.IsArchived)
            .OrderBy(group => group.Name)
            .Select(group => new GroupOption
            {
                Id = group.Id,
                Name = group.Name
            })
            .ToListAsync();
    }

    // A7 Create group: the creator becomes the group's Teacher.
    public async Task<GroupDetails> CreateGroupAsync(
        ClaimsPrincipal user,
        SaveGroupRequest request)
    {
        var input = Normalize(request);
        var userId = GetUserId(user);

        await using var context =
            await _contextFactory.CreateDbContextAsync();

        var workspaceId = await GetTeacherWorkspaceIdAsync(context, user);

        var group = new Group
        {
            WorkspaceId = workspaceId,
            OwnerUserId = userId,
            Name = input.Name,
            Description = input.Description,
            JoinFeeEgp = input.JoinFeeEgp,
            RenewalDay = input.RenewalDay,
            MinStudentsForPayout = input.MinStudentsForPayout,
            JoinToken = GroupBilling.NewJoinToken()
        };

        group.Members.Add(new GroupMember
        {
            UserId = userId,
            Role = GroupRole.Teacher,
            Status = GroupMemberStatus.Active
        });

        context.Groups.Add(group);
        await context.SaveChangesAsync();

        return await GetGroupAsync(user, group.Id)
            ?? throw new InvalidOperationException(
                "The group could not be loaded after saving.");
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
                IsArchived = group.IsArchived,
                CreatedAtUtc = group.CreatedAtUtc,
                MyRole = viewer.Role,
                IsOwner = group.OwnerUserId == userId,
                MemberCount = group.Members.Count(member =>
                    member.Status == GroupMemberStatus.Active),
                JoinFeeEgp = group.JoinFeeEgp,
                RenewalDay = group.RenewalDay,
                MinStudentsForPayout = group.MinStudentsForPayout,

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

        details.NextRenewalUtc =
            GroupBilling.NextRenewalAfter(now, details.RenewalDay);

        if (viewer.Role == GroupRole.Student)
        {
            details.PaidUntilUtc = viewer.PaidUntilUtc;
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

        if (group.OwnerUserId != userId)
        {
            throw new UnauthorizedAccessException();
        }

        var now = DateTime.UtcNow;

        // A new fee only applies to future payments; a new renewal day
        // only moves future renewals. Paid periods that exist stay as is.
        group.Name = input.Name;
        group.Description = input.Description;
        group.JoinFeeEgp = input.JoinFeeEgp;
        group.RenewalDay = input.RenewalDay;
        group.MinStudentsForPayout = input.MinStudentsForPayout;
        group.UpdatedAtUtc = now;

        // Lowering the minimum can release earnings straight away.
        await GroupBilling.RefreshPayoutUnlockAsync(context, group, now);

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

        if (group.OwnerUserId != userId)
        {
            throw new UnauthorizedAccessException();
        }

        group.IsArchived = archived;
        group.UpdatedAtUtc = DateTime.UtcNow;

        await context.SaveChangesAsync();

        return await GetGroupAsync(user, groupId);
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
                JoinedAtUtc = member.JoinedAtUtc
            })
            .ToListAsync();

        foreach (var row in rows)
        {
            row.CanManage = isStaff && GroupAccess.CanManage(
                viewer.Role,
                userId,
                row.Role,
                row.UserId);

            if (string.IsNullOrWhiteSpace(row.Name))
            {
                row.Name = row.Email ?? "Member";
            }
        }

        return rows;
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

        if (!GroupAccess.IsStaff(viewer.Role))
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

        if (!GroupAccess.IsStaff(viewer.Role) ||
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
        // renewal day, then pays like everyone else. Assistants don't pay.
        var now = DateTime.UtcNow;

        DateTime? paidUntil = request.Role == GroupRole.Student
            ? GroupBilling.NextRenewalAfter(now, group.RenewalDay)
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
                    existing.PaidUntilUtc = paidUntil;
                    break;
            }
        }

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
                 member.Role == GroupRole.Assistant) &&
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
        // earlier stay in the new group.
        var paidUntil = Later(from.PaidUntilUtc, to?.PaidUntilUtc);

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
                    to.PaidUntilUtc = paidUntil;
                    break;
            }
        }

        // Out of the old group. The paid period moved with them, so it is
        // cleared here and cannot be used twice.
        from.Status = GroupMemberStatus.Removed;
        from.PaidUntilUtc = null;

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
                group.Members.Any(member =>
                    member.UserId == userId &&
                    member.Status == GroupMemberStatus.Active &&
                    (member.Role == GroupRole.Teacher ||
                     member.Role == GroupRole.Assistant)));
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

        var archived = await context.Groups
            .Where(group => group.Id == groupId)
            .Select(group => (bool?)group.IsArchived)
            .FirstOrDefaultAsync();

        if (archived is not false)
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

        if (actor is null || target is null || userId == targetUserId)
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
                break;

            default:
                return false;
        }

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

        var workspaceId = await context.Groups
            .Where(group => group.Id == groupId)
            .Select(group => group.WorkspaceId)
            .FirstAsync();

        var lessons = await context.Lessons
            .AsNoTracking()
            .Where(lesson =>
                lesson.GroupId == groupId &&
                lesson.WorkspaceId == workspaceId &&
                !lesson.IsArchived)
            .OrderByDescending(lesson => lesson.CreatedAtUtc)
            .ThenByDescending(lesson => lesson.Id)
            .Select(lesson => new ClassroomLesson
            {
                Id = lesson.Id,
                Title = lesson.Title,
                Summary = lesson.Summary,
                CreatedAtUtc = lesson.CreatedAtUtc,
                MaterialCount = lesson.Materials.Count(material =>
                    isStaff || material.IsPublished)
            })
            .ToListAsync();

        // From the start of today, so a session in progress still shows.
        var from = DateTime.UtcNow.Date;

        var sessions = await context.ClassSessions
            .AsNoTracking()
            .Where(session =>
                session.GroupId == groupId &&
                session.WorkspaceId == workspaceId &&
                session.EndsAtUtc >= from &&
                (isStaff || session.Status == SessionStatus.Scheduled))
            .OrderBy(session => session.StartsAtUtc)
            .Take(20)
            .Select(session => new ClassroomSession
            {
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
                Title = item.Title,
                Body = item.Body,
                IsForThisGroup = item.GroupId == groupId,
                PublishedAtUtc = item.PublishedAtUtc
            })
            .ToListAsync();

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

        return assistantId
            ?? throw new ValidationException(
                "No account with the Assistant role was found for that email.");
    }

    private static SaveGroupRequest Normalize(SaveGroupRequest request)
    {
        var input = new SaveGroupRequest
        {
            Name = (request.Name ?? string.Empty).Trim(),
            Description = string.IsNullOrWhiteSpace(request.Description)
                ? null
                : request.Description.Trim(),

            // Whole piastres only; the range check below sees the rounded fee.
            JoinFeeEgp = Math.Round(
                request.JoinFeeEgp,
                2,
                MidpointRounding.AwayFromZero),
            RenewalDay = request.RenewalDay,
            MinStudentsForPayout = request.MinStudentsForPayout
        };

        Validator.ValidateObject(
            input,
            new ValidationContext(input),
            validateAllProperties: true);

        return input;
    }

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
