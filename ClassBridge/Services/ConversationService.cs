using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

public class ConversationService
{
    private const int MaxConversations = 100;
    private const int MaxMessages = 200;
    private const int PreviewLength = 80;

    private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;
    private readonly NotificationService _notifications;
    private readonly ILogger<ConversationService> _logger;

    public ConversationService(
        IDbContextFactory<ApplicationDbContext> contextFactory,
        NotificationService notifications,
        ILogger<ConversationService> logger)
    {
        _contextFactory = contextFactory;
        _notifications = notifications;
        _logger = logger;
    }

    // An assistant is staff without a workspace of their own.
    private sealed record Access(string UserId, bool IsStaff, int? WorkspaceId)
    {
        public bool IsTeacher => IsStaff && WorkspaceId is not null;
    }

    public async Task<ConversationListResponse> GetConversationsAsync(
        ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);
        var access = await GetAccessAsync(context, user);

        var conversations = await Visible(context, access)
            .AsNoTracking()
            .OrderByDescending(c => c.LastMessageAtUtc)
            .Take(MaxConversations)
            .ToListAsync(cancellationToken);

        var ids = conversations.Select(c => c.Id).ToList();

        var lastMessages = await context.ConversationMessages
            .AsNoTracking()
            .Where(m => ids.Contains(m.ConversationId))
            .GroupBy(m => m.ConversationId)
            .Select(g => g
                .OrderByDescending(m => m.SentAtUtc)
                .ThenByDescending(m => m.Id)
                .Select(m => new { m.ConversationId, m.Body })
                .First())
            .ToListAsync(cancellationToken);

        var unreadQuery = context.ConversationMessages
            .AsNoTracking()
            .Where(m => ids.Contains(m.ConversationId) &&
                        m.SenderUserId != access.UserId);

        // Which side the reader is on is decided per conversation: an assistant
        // is on the staff side with parents and students, and on the other side
        // when a teacher wrote to them.
        var me = access.UserId;
        unreadQuery = unreadQuery.Where(m => m.Conversation.StaffUserId == me
            ? m.SentAtUtc > (m.Conversation.StaffLastReadAtUtc ?? DateTime.MinValue)
            : m.SentAtUtc > (m.Conversation.ParticipantLastReadAtUtc ?? DateTime.MinValue));

        var unread = await unreadQuery
            .GroupBy(m => m.ConversationId)
            .Select(g => new { ConversationId = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);

        var otherIds = conversations
            .Select(c => StaffSide(access, c) ? c.ParticipantUserId : c.StaffUserId)
            .Distinct()
            .ToList();

        var names = await GetNamesAsync(context, otherIds, cancellationToken);
        var studentIds = access.IsStaff
            ? await GetStudentUserIdsAsync(
                context, access.WorkspaceId, otherIds, cancellationToken)
            : [];
        var assistantIds = access.IsStaff
            ? await GetAssistantIdsAsync(context, otherIds, cancellationToken)
            : [];
        var ownerIds = conversations.All(c => StaffSide(access, c))
            ? []
            : await GetOwnerIdsAsync(
                context, conversations.Select(c => c.WorkspaceId), cancellationToken);

        var items = conversations.Select(c =>
        {
            var staffSide = StaffSide(access, c);
            var otherId = staffSide ? c.ParticipantUserId : c.StaffUserId;
            var body = lastMessages
                .FirstOrDefault(m => m.ConversationId == c.Id)?.Body ?? string.Empty;

            return new ConversationItem
            {
                Id = c.Id,
                OtherUserId = otherId,
                OtherName = names.GetValueOrDefault(otherId, "Unknown user"),
                OtherRole = OtherRole(staffSide, otherId, studentIds, ownerIds, assistantIds),
                LastMessagePreview = body.Length > PreviewLength
                    ? body[..PreviewLength] + "..."
                    : body,
                LastMessageAtUtc = c.LastMessageAtUtc,
                UnreadCount = unread
                    .FirstOrDefault(u => u.ConversationId == c.Id)?.Count ?? 0
            };
        }).ToList();

        return new ConversationListResponse
        {
            Items = items,
            TotalUnread = items.Sum(i => i.UnreadCount)
        };
    }

    public async Task<ConversationDetails?> GetConversationAsync(
        ClaimsPrincipal user,
        int id,
        CancellationToken cancellationToken = default)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);
        var access = await GetAccessAsync(context, user);

        return await LoadDetailsAsync(context, access, id, cancellationToken);
    }

    public async Task<List<ConversationRecipient>> GetRecipientsAsync(
        ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);
        var access = await GetAccessAsync(context, user);

        if (access.IsStaff && access.WorkspaceId is null)
        {
            return (await LoadAssistantRecipientsAsync(context, access.UserId, cancellationToken))
                .Select(r => r.Recipient)
                .ToList();
        }

        if (!access.IsTeacher)
        {
            throw new UnauthorizedAccessException();
        }

        return (await LoadRecipientsAsync(
                context, access.WorkspaceId!.Value, cancellationToken))
            .Concat(await LoadTeacherAssistantsAsync(
                context, access.WorkspaceId!.Value, cancellationToken))
            .OrderBy(r => r.Name)
            .ThenBy(r => r.Role)
            .ToList();
    }

    // The assistants of the teacher's active groups.
    private static async Task<List<ConversationRecipient>> LoadTeacherAssistantsAsync(
        ApplicationDbContext context,
        int workspaceId,
        CancellationToken cancellationToken)
    {
        var ids = await context.GroupMembers
            .AsNoTracking()
            .Where(m => m.Group.WorkspaceId == workspaceId &&
                        m.Role == GroupRole.Assistant &&
                        m.Status == GroupMemberStatus.Active &&
                        !m.Group.IsArchived)
            .Select(m => m.UserId)
            .Distinct()
            .ToListAsync(cancellationToken);

        var names = await GetNamesAsync(context, ids, cancellationToken);

        return ids.Select(id => new ConversationRecipient
        {
            UserId = id,
            Name = names.GetValueOrDefault(id, "Assistant"),
            Role = AppRoles.Assistant,
            Detail = "Assistant"
        }).ToList();
    }

    private static async Task<List<string>> GetAssistantIdsAsync(
        ApplicationDbContext context,
        List<string> userIds,
        CancellationToken cancellationToken)
    {
        return await context.GroupMembers
            .AsNoTracking()
            .Where(m => userIds.Contains(m.UserId) && m.Role == GroupRole.Assistant)
            .Select(m => m.UserId)
            .Distinct()
            .ToListAsync(cancellationToken);
    }

    private static bool StaffSide(Access access, Conversation conversation) =>
        access.IsStaff && conversation.StaffUserId == access.UserId;

    // An assistant may write to the students of the groups they assist, and
    // to those students' confirmed parents. Each recipient comes with the
    // workspace the conversation belongs to.
    private static async Task<List<(ConversationRecipient Recipient, int WorkspaceId)>> LoadAssistantRecipientsAsync(
        ApplicationDbContext context,
        string assistantId,
        CancellationToken cancellationToken)
    {
        var groupIds = await context.GroupMembers
            .AsNoTracking()
            .StillOpen()
            .Where(m => m.UserId == assistantId &&
                        m.Role == GroupRole.Assistant &&
                        m.Status == GroupMemberStatus.Active &&
                        !m.Group.IsArchived)
            .Select(m => m.GroupId)
            .ToListAsync(cancellationToken);

        var students = (await context.GroupMembers
            .AsNoTracking()
            .Where(m => groupIds.Contains(m.GroupId) &&
                        m.Role == GroupRole.Student &&
                        m.Status == GroupMemberStatus.Active)
            .Select(m => new { m.UserId, m.Group.WorkspaceId })
            .ToListAsync(cancellationToken))
            .GroupBy(m => m.UserId)
            .Select(g => g.First())
            .ToList();

        var studentIds = students.Select(s => s.UserId).ToList();

        var links = await context.Users
            .AsNoTracking()
            .Where(u => studentIds.Contains(u.Id) &&
                        u.ParentUserId != null &&
                        u.ParentLinkStatus == ParentLinks.Confirmed)
            .Select(u => new { StudentUserId = u.Id, ParentUserId = u.ParentUserId! })
            .ToListAsync(cancellationToken);

        var names = await GetNamesAsync(
            context,
            studentIds.Concat(links.Select(l => l.ParentUserId)).Distinct().ToList(),
            cancellationToken);

        var result = students
            .Select(s => (new ConversationRecipient
            {
                UserId = s.UserId,
                Name = names.GetValueOrDefault(s.UserId, "Student"),
                Role = AppRoles.Student
            }, s.WorkspaceId))
            .ToList();

        foreach (var parent in links.GroupBy(l => l.ParentUserId))
        {
            var children = parent
                .Select(l => names.GetValueOrDefault(l.StudentUserId, "Student"))
                .ToList();
            var workspaceId = students.First(s => s.UserId == parent.First().StudentUserId).WorkspaceId;

            result.Add((new ConversationRecipient
            {
                UserId = parent.Key,
                Name = names.GetValueOrDefault(parent.Key, "Parent"),
                Role = AppRoles.Parent,
                Detail = "Parent of " + string.Join(", ", children)
            }, workspaceId));
        }

        // The teachers of the groups they assist.
        var owners = await context.GroupMembers
            .AsNoTracking()
            .Where(m => groupIds.Contains(m.GroupId))
            .Where(m => m.Group.OwnerUserId != assistantId)
            .Select(m => new { m.Group.OwnerUserId, m.Group.WorkspaceId })
            .Distinct()
            .ToListAsync(cancellationToken);
        var ownerNames = await GetNamesAsync(
            context, owners.Select(o => o.OwnerUserId).Distinct().ToList(), cancellationToken);

        foreach (var owner in owners.GroupBy(o => o.OwnerUserId))
        {
            result.Add((new ConversationRecipient
            {
                UserId = owner.Key,
                Name = ownerNames.GetValueOrDefault(owner.Key, "Teacher"),
                Role = AppRoles.Teacher,
                Detail = "Teacher"
            }, owner.First().WorkspaceId));
        }

        return result
            .OrderBy(r => r.Item1.Name)
            .ThenBy(r => r.Item1.Role)
            .ToList();
    }

    public async Task<ConversationDetails> StartConversationAsync(
        ClaimsPrincipal user,
        StartConversationRequest request,
        CancellationToken cancellationToken = default)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);
        var access = await GetAccessAsync(context, user);
        var isAssistant = access.IsStaff && access.WorkspaceId is null;

        if (!access.IsTeacher && !isAssistant)
        {
            throw new UnauthorizedAccessException();
        }

        var body = NormalizeBody(request.Message);
        int workspaceId;

        // A conversation between a teacher and an assistant always has the
        // teacher on the staff side, whoever writes first.
        var staffId = access.UserId;
        var participantId = request.RecipientUserId;

        if (isAssistant)
        {
            var allowed = await LoadAssistantRecipientsAsync(context, access.UserId, cancellationToken);
            var match = allowed.FirstOrDefault(r => r.Recipient.UserId == request.RecipientUserId);

            if (match.Recipient is null)
            {
                throw new ValidationException(
                    "You can only message the teacher and students of your groups and their linked parents.");
            }

            workspaceId = match.WorkspaceId;

            if (match.Recipient.Role == AppRoles.Teacher)
            {
                (staffId, participantId) = (request.RecipientUserId, access.UserId);
            }
        }
        else
        {
            workspaceId = access.WorkspaceId!.Value;

            var recipients = (await LoadRecipientsAsync(
                    context, workspaceId, cancellationToken))
                .Concat(await LoadTeacherAssistantsAsync(
                    context, workspaceId, cancellationToken));

            if (!recipients.Any(r => r.UserId == request.RecipientUserId))
            {
                throw new ValidationException(
                    "You can only message students, linked parents and assistants of your workspace.");
            }
        }

        var conversation = await context.Conversations.FirstOrDefaultAsync(
            c => c.WorkspaceId == workspaceId &&
                 c.StaffUserId == staffId &&
                 c.ParticipantUserId == participantId,
            cancellationToken);

        if (conversation is null)
        {
            conversation = new Conversation
            {
                WorkspaceId = workspaceId,
                StaffUserId = staffId,
                ParticipantUserId = participantId
            };
            context.Conversations.Add(conversation);
        }

        AddMessage(context, conversation, access, body);
        await context.SaveChangesAsync(cancellationToken);

        await NotifyAsync(context, conversation, access, cancellationToken);

        return (await LoadDetailsAsync(
            context, access, conversation.Id, cancellationToken))!;
    }

    // Who a parent or student may write to: the teacher and the active assistants
    // of every active group the student (or the parent's confirmed children) is in.
    public async Task<List<FamilyStaffGroup>> GetFamilyStaffAsync(
        ClaimsPrincipal user,
        CancellationToken cancellationToken = default)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);

        var familyId = FamilyId(user);
        var rows = await LoadFamilyStaffAsync(context, familyId, user.IsInRole(AppRoles.Student), cancellationToken);

        var conversations = await context.Conversations
            .AsNoTracking()
            .Where(c => c.ParticipantUserId == familyId)
            .Select(c => new { c.Id, c.WorkspaceId, c.StaffUserId })
            .ToListAsync(cancellationToken);

        var names = await GetNamesAsync(
            context,
            rows.SelectMany(row => row.Staff.Select(s => s.UserId)).Distinct().ToList(),
            cancellationToken);

        return rows.Select(row => new FamilyStaffGroup
        {
            GroupId = row.GroupId,
            GroupName = row.GroupName,
            SubjectName = row.SubjectName,
            Children = row.Children,
            Staff = row.Staff.Select(staff => new FamilyStaffMember
            {
                UserId = staff.UserId,
                Name = names.GetValueOrDefault(staff.UserId, "Unknown user"),
                Role = staff.IsTeacher ? AppRoles.Teacher : AppRoles.Assistant,
                ConversationId = conversations
                    .Where(c => c.WorkspaceId == row.WorkspaceId && c.StaffUserId == staff.UserId)
                    .Select(c => (int?)c.Id)
                    .FirstOrDefault()
            }).ToList()
        }).ToList();
    }

    // A parent or student writes to a teacher or assistant from that list. The
    // conversation is opened the first time.
    public async Task<ConversationDetails> MessageStaffAsync(
        ClaimsPrincipal user,
        StartConversationRequest request,
        CancellationToken cancellationToken = default)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);

        var familyId = FamilyId(user);
        var access = new Access(familyId, false, null);
        var body = NormalizeBody(request.Message);

        var rows = await LoadFamilyStaffAsync(context, familyId, user.IsInRole(AppRoles.Student), cancellationToken);
        var workspaceId = rows
            .Where(row => row.Staff.Any(s => s.UserId == request.RecipientUserId))
            .Select(row => (int?)row.WorkspaceId)
            .FirstOrDefault();

        if (workspaceId is null)
        {
            throw new ValidationException(
                "You can only write to the teachers and assistants of your own groups.");
        }

        await MessagingLimitService.EnsureCanSendAsync(
            context, workspaceId.Value, familyId, cancellationToken);

        var conversation = await context.Conversations.FirstOrDefaultAsync(
            c => c.WorkspaceId == workspaceId &&
                 c.StaffUserId == request.RecipientUserId &&
                 c.ParticipantUserId == familyId,
            cancellationToken);

        if (conversation is null)
        {
            conversation = new Conversation
            {
                WorkspaceId = workspaceId.Value,
                StaffUserId = request.RecipientUserId,
                ParticipantUserId = familyId
            };
            context.Conversations.Add(conversation);
        }

        AddMessage(context, conversation, access, body);
        await context.SaveChangesAsync(cancellationToken);

        await NotifyAsync(context, conversation, access, cancellationToken);

        return (await LoadDetailsAsync(
            context, access, conversation.Id, cancellationToken))!;
    }

    private static string FamilyId(ClaimsPrincipal user)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);

        if (user.Identity?.IsAuthenticated != true ||
            string.IsNullOrWhiteSpace(userId) ||
            !(user.IsInRole(AppRoles.Parent) || user.IsInRole(AppRoles.Student)))
        {
            throw new UnauthorizedAccessException();
        }

        return userId;
    }

    private sealed record FamilyStaffRow(
        int GroupId,
        int WorkspaceId,
        string GroupName,
        string? SubjectName,
        List<string> Children,
        List<(string UserId, bool IsTeacher)> Staff);

    private static async Task<List<FamilyStaffRow>> LoadFamilyStaffAsync(
        ApplicationDbContext context,
        string familyId,
        bool isStudent,
        CancellationToken cancellationToken)
    {
        var children = await context.Users
            .AsNoTracking()
            .Where(u => isStudent
                ? u.Id == familyId
                : u.ParentUserId == familyId && u.ParentLinkStatus == ParentLinks.Confirmed)
            .Select(u => new { u.Id, u.FullName, u.UserName })
            .ToListAsync(cancellationToken);

        if (children.Count == 0)
        {
            return [];
        }

        var childIds = children.Select(c => c.Id).ToList();

        var memberships = await context.GroupMembers
            .AsNoTracking()
            .Where(m => childIds.Contains(m.UserId) &&
                        m.Role == GroupRole.Student &&
                        m.Status == GroupMemberStatus.Active &&
                        !m.Group.IsArchived &&
                        m.Group.Workspace.IsActive)
            .Select(m => new
            {
                m.GroupId,
                m.UserId,
                m.Group.WorkspaceId,
                m.Group.Name,
                Subject = m.Group.Subject != null ? m.Group.Subject.Name : null,
                m.Group.OwnerUserId
            })
            .ToListAsync(cancellationToken);

        var groupIds = memberships.Select(m => m.GroupId).Distinct().ToList();

        var assistants = await context.GroupMembers
            .AsNoTracking()
            .Where(m => groupIds.Contains(m.GroupId) &&
                        m.Role == GroupRole.Assistant &&
                        m.Status == GroupMemberStatus.Active)
            .Select(m => new { m.GroupId, m.UserId })
            .ToListAsync(cancellationToken);

        string ChildName(string id)
        {
            var child = children.First(c => c.Id == id);
            return string.IsNullOrWhiteSpace(child.FullName)
                ? child.UserName ?? "Your child"
                : child.FullName.Trim();
        }

        return memberships
            .GroupBy(m => m.GroupId)
            .Select(group =>
            {
                var first = group.First();
                var staff = new List<(string UserId, bool IsTeacher)>();

                if (!string.IsNullOrWhiteSpace(first.OwnerUserId))
                {
                    staff.Add((first.OwnerUserId, true));
                }

                staff.AddRange(assistants
                    .Where(a => a.GroupId == group.Key && a.UserId != first.OwnerUserId)
                    .Select(a => a.UserId)
                    .Distinct()
                    .Select(id => (id, false)));

                return new FamilyStaffRow(
                    group.Key,
                    first.WorkspaceId,
                    first.Name,
                    first.Subject,
                    group.Select(m => ChildName(m.UserId)).Distinct().ToList(),
                    staff);
            })
            .Where(row => row.Staff.Count > 0)
            .OrderBy(row => row.GroupName)
            .ToList();
    }

    public async Task<ConversationMessageItem?> SendMessageAsync(
        ClaimsPrincipal user,
        int conversationId,
        SendMessageRequest request,
        CancellationToken cancellationToken = default)
    {
        await using var context =
            await _contextFactory.CreateDbContextAsync(cancellationToken);
        var access = await GetAccessAsync(context, user);
        var body = NormalizeBody(request.Body);

        var conversation = await Visible(context, access)
            .FirstOrDefaultAsync(c => c.Id == conversationId, cancellationToken);

        if (conversation is null)
        {
            return null;
        }

        if (!access.IsStaff)
        {
            await MessagingLimitService.EnsureCanSendAsync(
                context, conversation.WorkspaceId, access.UserId, cancellationToken);
        }

        var message = AddMessage(context, conversation, access, body);
        await context.SaveChangesAsync(cancellationToken);

        await NotifyAsync(context, conversation, access, cancellationToken);

        var senderName = (await GetNamesAsync(
            context, [access.UserId], cancellationToken))
            .GetValueOrDefault(access.UserId, "Me");

        return new ConversationMessageItem
        {
            Id = message.Id,
            SenderName = senderName,
            Body = message.Body,
            SentAtUtc = message.SentAtUtc,
            IsMine = true
        };
    }

    private async Task<ConversationDetails?> LoadDetailsAsync(
        ApplicationDbContext context,
        Access access,
        int id,
        CancellationToken cancellationToken)
    {
        var conversation = await Visible(context, access)
            .FirstOrDefaultAsync(c => c.Id == id, cancellationToken);

        if (conversation is null)
        {
            return null;
        }

        var staffSide = StaffSide(access, conversation);
        var otherId = staffSide
            ? conversation.ParticipantUserId
            : conversation.StaffUserId;

        var messages = await context.ConversationMessages
            .AsNoTracking()
            .Where(m => m.ConversationId == id)
            .OrderByDescending(m => m.SentAtUtc)
            .ThenByDescending(m => m.Id)
            .Take(MaxMessages)
            .ToListAsync(cancellationToken);
        messages.Reverse();

        var names = await GetNamesAsync(
            context,
            [access.UserId, otherId],
            cancellationToken);

        var studentIds = access.IsStaff
            ? await GetStudentUserIdsAsync(
                context, conversation.WorkspaceId, [otherId], cancellationToken)
            : [];
        var assistantIds = access.IsStaff
            ? await GetAssistantIdsAsync(context, [otherId], cancellationToken)
            : [];
        var ownerIds = staffSide
            ? []
            : await GetOwnerIdsAsync(context, [conversation.WorkspaceId], cancellationToken);

        var now = DateTime.UtcNow;
        if (staffSide)
        {
            conversation.StaffLastReadAtUtc = now;
        }
        else
        {
            conversation.ParticipantLastReadAtUtc = now;
        }

        await context.SaveChangesAsync(cancellationToken);

        return new ConversationDetails
        {
            Id = conversation.Id,
            OtherName = names.GetValueOrDefault(otherId, "Unknown user"),
            OtherRole = OtherRole(staffSide, otherId, studentIds, ownerIds, assistantIds),
            Messages = messages.Select(m => new ConversationMessageItem
            {
                Id = m.Id,
                SenderName = names.GetValueOrDefault(m.SenderUserId, "Unknown user"),
                Body = m.Body,
                SentAtUtc = m.SentAtUtc,
                IsMine = m.SenderUserId == access.UserId
            }).ToList()
        };
    }

    internal static async Task<List<ConversationRecipient>> LoadRecipientsAsync(
        ApplicationDbContext context,
        int workspaceId,
        CancellationToken cancellationToken)
    {
        var students = await context.Students
            .AsNoTracking()
            .Where(s => s.WorkspaceId == workspaceId &&
                        !s.IsArchived &&
                        s.UserId != null)
            .Select(s => new { UserId = s.UserId!, s.FullName, s.StudentCode })
            .ToListAsync(cancellationToken);

        var studentUserIds = students.Select(s => s.UserId).ToList();

        var links = await context.Users
            .AsNoTracking()
            .Where(u => studentUserIds.Contains(u.Id) &&
                        u.ParentUserId != null &&
                        u.ParentLinkStatus == ParentLinks.Confirmed)
            .Select(u => new { StudentUserId = u.Id, ParentUserId = u.ParentUserId! })
            .ToListAsync(cancellationToken);

        var parentIds = links.Select(l => l.ParentUserId).Distinct().ToList();
        var parentNames = await GetNamesAsync(context, parentIds, cancellationToken);

        var result = students.Select(s => new ConversationRecipient
        {
            UserId = s.UserId,
            Name = s.FullName,
            Role = AppRoles.Student,
            Detail = s.StudentCode
        }).ToList();

        foreach (var parentId in parentIds)
        {
            var children = links
                .Where(l => l.ParentUserId == parentId)
                .Select(l => students.First(s => s.UserId == l.StudentUserId).FullName)
                .ToList();

            result.Add(new ConversationRecipient
            {
                UserId = parentId,
                Name = parentNames.GetValueOrDefault(parentId, "Parent"),
                Role = AppRoles.Parent,
                Detail = "Parent of " + string.Join(", ", children)
            });
        }

        return result
            .OrderBy(r => r.Name)
            .ThenBy(r => r.Role)
            .ToList();
    }

    private static ConversationMessage AddMessage(
        ApplicationDbContext context,
        Conversation conversation,
        Access access,
        string body)
    {
        var now = DateTime.UtcNow;

        var message = new ConversationMessage
        {
            Conversation = conversation,
            SenderUserId = access.UserId,
            Body = body,
            SentAtUtc = now
        };

        context.ConversationMessages.Add(message);
        conversation.LastMessageAtUtc = now;

        if (StaffSide(access, conversation))
        {
            conversation.StaffLastReadAtUtc = now;
        }
        else
        {
            conversation.ParticipantLastReadAtUtc = now;
        }

        return message;
    }

    private async Task NotifyAsync(
        ApplicationDbContext context,
        Conversation conversation,
        Access access,
        CancellationToken cancellationToken)
    {
        try
        {
            var recipientId = StaffSide(access, conversation)
                ? conversation.ParticipantUserId
                : conversation.StaffUserId;

            var senderName = (await GetNamesAsync(
                context, [access.UserId], cancellationToken))
                .GetValueOrDefault(access.UserId, "Someone");

            await _notifications.CreateAsync(
                conversation.WorkspaceId,
                recipientId,
                NotificationType.Message,
                "New message",
                $"{senderName} sent you a message.",
                $"/conversations/{conversation.Id}");
        }
        catch (Exception exception)
        {
            _logger.LogError(
                exception,
                "Could not create a notification for conversation {ConversationId}.",
                conversation.Id);
        }
    }

    private static string NormalizeBody(string? body)
    {
        var text = body?.Trim() ?? string.Empty;

        if (text.Length == 0)
        {
            throw new ValidationException("Message is required.");
        }

        if (text.Length > ConversationLimits.MaxMessageLength)
        {
            throw new ValidationException(
                $"Message must be {ConversationLimits.MaxMessageLength} characters or fewer.");
        }

        return text;
    }

    private static string OtherRole(
        bool staffSide,
        string otherUserId,
        List<string> studentUserIds,
        List<string> ownerUserIds,
        List<string> assistantUserIds)
    {
        if (!staffSide)
        {
            return ownerUserIds.Contains(otherUserId)
                ? AppRoles.Teacher
                : AppRoles.Assistant;
        }

        if (studentUserIds.Contains(otherUserId)) return AppRoles.Student;

        return assistantUserIds.Contains(otherUserId)
            ? AppRoles.Assistant
            : AppRoles.Parent;
    }

    private static IQueryable<Conversation> Visible(
        ApplicationDbContext context,
        Access access)
    {
        if (!access.IsStaff)
        {
            return context.Conversations.Where(c =>
                c.ParticipantUserId == access.UserId);
        }

        // An assistant has no workspace of their own: they see the
        // conversations addressed to them in any workspace.
        return access.WorkspaceId is { } workspaceId
            ? context.Conversations.Where(c =>
                c.WorkspaceId == workspaceId &&
                c.StaffUserId == access.UserId)
            : context.Conversations.Where(c =>
                c.StaffUserId == access.UserId ||
                c.ParticipantUserId == access.UserId);
    }

    private static async Task<List<string>> GetOwnerIdsAsync(
        ApplicationDbContext context,
        IEnumerable<int> workspaceIds,
        CancellationToken cancellationToken)
    {
        var ids = workspaceIds.Distinct().ToList();

        return ids.Count == 0
            ? []
            : await context.Workspaces
                .AsNoTracking()
                .Where(w => ids.Contains(w.Id))
                .Select(w => w.OwnerUserId)
                .Distinct()
                .ToListAsync(cancellationToken);
    }

    private static async Task<Dictionary<string, string>> GetNamesAsync(
        ApplicationDbContext context,
        List<string> userIds,
        CancellationToken cancellationToken)
    {
        var users = await context.Users
            .AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.FullName, u.UserName })
            .ToListAsync(cancellationToken);

        return users.ToDictionary(
            u => u.Id,
            u => string.IsNullOrWhiteSpace(u.FullName)
                ? u.UserName ?? "Unknown user"
                : u.FullName);
    }

    private static Task<List<string>> GetStudentUserIdsAsync(
        ApplicationDbContext context,
        int? workspaceId,
        List<string> userIds,
        CancellationToken cancellationToken)
    {
        return context.Students
            .AsNoTracking()
            .Where(s => (workspaceId == null || s.WorkspaceId == workspaceId) &&
                        s.UserId != null &&
                        userIds.Contains(s.UserId))
            .Select(s => s.UserId!)
            .ToListAsync(cancellationToken);
    }

    // Teachers and assistants act as staff. Students and parents only see
    // their own conversations. Only the teacher starts conversations; an
    // assistant answers the parents who write to them, in any workspace
    // they assist in.
    private static async Task<Access> GetAccessAsync(
        ApplicationDbContext context,
        ClaimsPrincipal user)
    {
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);

        if (user.Identity?.IsAuthenticated != true ||
            string.IsNullOrWhiteSpace(userId))
        {
            throw new UnauthorizedAccessException();
        }

        if (user.IsInRole(AppRoles.Student) || user.IsInRole(AppRoles.Parent))
        {
            return new Access(userId, false, null);
        }

        if (!user.IsInRole(AppRoles.Teacher))
        {
            if (user.IsInRole(AppRoles.Assistant))
            {
                return new Access(userId, true, null);
            }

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

        return new Access(
            userId,
            true,
            workspaceId ?? throw new UnauthorizedAccessException(
                "No accessible workspace was found."));
    }
}