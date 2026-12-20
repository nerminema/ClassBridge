using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using ClassBridge.Data;
using ClassBridge.Models;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// The "Staff" group chat of a teacher's workspace. Members are the teacher and
// every assistant of an active group of that workspace, worked out when the chat
// is opened, so nobody has to be added or removed by hand.
public sealed class StaffChatService(
    IDbContextFactory<ApplicationDbContext> contextFactory,
    AuthenticationStateProvider authentication,
    NotificationService notifications,
    ILogger<StaffChatService> logger) : IStaffChatGateway
{
    private const int MaxMessages = 300;
    private const int PreviewLength = 60;

    private const string CommunityName = "ClassBridge Community";

    private sealed record Who(string UserId, bool IsTeacher, bool IsAdmin)
    {
        public bool InCommunity => IsTeacher || IsAdmin;
    }

    private async Task<Who?> WhoAsync()
    {
        var user = (await authentication.GetAuthenticationStateAsync()).User;
        var id = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (user.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(id)) return null;
        var teacher = user.IsInRole(AppRoles.Teacher);
        var admin = user.IsInRole(AppRoles.Admin);
        if (teacher || admin || user.IsInRole(AppRoles.Assistant)) return new Who(id, teacher, admin);
        return null;
    }

    // The one chat that every teacher and admin shares; assistants never see it.
    private static async Task<StaffChat> EnsureCommunityAsync(ApplicationDbContext db)
    {
        var chat = await db.StaffChats.FirstOrDefaultAsync(c => c.IsCommunity);
        if (chat is not null) return chat;

        chat = new StaffChat { IsCommunity = true, Name = CommunityName };
        db.StaffChats.Add(chat);
        await db.SaveChangesAsync();
        return chat;
    }

    private static async Task<List<(string UserId, string Name, string Role)>> CommunityMembersAsync(ApplicationDbContext db)
    {
        var rows = await (
            from ur in db.UserRoles
            join r in db.Roles on ur.RoleId equals r.Id
            join u in db.Users on ur.UserId equals u.Id
            where (r.Name == AppRoles.Teacher || r.Name == AppRoles.Admin) && !u.IsDisabled
            select new { u.Id, u.FullName, u.UserName, Role = r.Name })
            .AsNoTracking().ToListAsync();

        return rows
            .GroupBy(r => r.Id)
            .Select(g => (
                g.Key,
                string.IsNullOrWhiteSpace(g.First().FullName) ? g.First().UserName ?? "Unknown user" : g.First().FullName.Trim(),
                g.Any(r => r.Role == AppRoles.Admin) ? AppRoles.Admin : AppRoles.Teacher))
            .OrderBy(m => m.Item3 == AppRoles.Admin ? 0 : 1).ThenBy(m => m.Item2)
            .ToList();
    }

    // The workspaces whose staff chat this person belongs to.
    private static async Task<List<int>> WorkspacesAsync(ApplicationDbContext db, Who who)
    {
        if (who.IsTeacher)
        {
            var own = await db.Workspaces.AsNoTracking()
                .Where(w => w.IsActive && w.OwnerUserId == who.UserId)
                .OrderBy(w => w.Id).Select(w => (int?)w.Id).FirstOrDefaultAsync();
            return own is { } id ? [id] : [];
        }

        return await db.GroupMembers.AsNoTracking()
            .Where(m => m.UserId == who.UserId && m.Role == GroupRole.Assistant &&
                        m.Status == GroupMemberStatus.Active && !m.Group.IsArchived &&
                        m.Group.Workspace.IsActive)
            .Select(m => m.Group.WorkspaceId).Distinct().ToListAsync();
    }

    private static async Task<StaffChat> EnsureAsync(ApplicationDbContext db, int workspaceId)
    {
        var chat = await db.StaffChats.SingleOrDefaultAsync(c => c.WorkspaceId == workspaceId);
        if (chat is not null) return chat;

        chat = new StaffChat { WorkspaceId = workspaceId };
        db.StaffChats.Add(chat);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // Someone else created it at the same moment.
            db.Entry(chat).State = EntityState.Detached;
            chat = await db.StaffChats.SingleAsync(c => c.WorkspaceId == workspaceId);
        }
        return chat;
    }

    // Teacher first, then the assistants, by name.
    private static async Task<List<(string UserId, string Name, string Role)>> MembersAsync(
        ApplicationDbContext db, int workspaceId)
    {
        var ownerId = await db.Workspaces.AsNoTracking().Where(w => w.Id == workspaceId)
            .Select(w => w.OwnerUserId).SingleAsync();

        var assistantIds = await db.GroupMembers.AsNoTracking()
            .Where(m => m.Group.WorkspaceId == workspaceId && m.Role == GroupRole.Assistant &&
                        m.Status == GroupMemberStatus.Active && !m.Group.IsArchived && m.UserId != ownerId)
            .Select(m => m.UserId).Distinct().ToListAsync();

        var ids = assistantIds.Append(ownerId).ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id) && !u.IsDisabled)
            .Select(u => new { u.Id, u.FullName, u.UserName }).ToListAsync();

        string Name(string id)
        {
            var user = names.FirstOrDefault(n => n.Id == id);
            return string.IsNullOrWhiteSpace(user?.FullName) ? user?.UserName ?? "Unknown user" : user.FullName.Trim();
        }

        return names.Select(n => n.Id)
            .OrderBy(id => id == ownerId ? 0 : 1).ThenBy(Name)
            .Select(id => (id, Name(id), id == ownerId ? AppRoles.Teacher : AppRoles.Assistant))
            .ToList();
    }

    public async Task<List<StaffChatSummary>> GetChatsAsync()
    {
        var who = await WhoAsync();
        if (who is null) return [];

        await using var db = await contextFactory.CreateDbContextAsync();
        var result = new List<StaffChatSummary>();

        if (who.InCommunity)
        {
            var community = await EnsureCommunityAsync(db);
            result.Add(await SummaryAsync(db, community, who, (await CommunityMembersAsync(db)).Count));
        }

        foreach (var workspaceId in await WorkspacesAsync(db, who))
        {
            var chat = await EnsureAsync(db, workspaceId);
            result.Add(await SummaryAsync(db, chat, who, (await MembersAsync(db, workspaceId)).Count));
        }

        return result;
    }

    private static async Task<StaffChatSummary> SummaryAsync(ApplicationDbContext db, StaffChat chat, Who who, int members)
    {
        var read = await db.StaffChatReads.AsNoTracking()
            .Where(r => r.StaffChatId == chat.Id && r.UserId == who.UserId)
            .Select(r => (DateTime?)r.LastReadAtUtc).SingleOrDefaultAsync()
            // Someone who has never opened the chat only counts what was written after they registered.
            ?? await db.Users.AsNoTracking().Where(u => u.Id == who.UserId)
                .Select(u => u.CreatedAtUtc).SingleOrDefaultAsync();

        var last = await db.StaffChatMessages.AsNoTracking()
            .Where(m => m.StaffChatId == chat.Id)
            .OrderByDescending(m => m.SentAtUtc).ThenByDescending(m => m.Id)
            .Select(m => new { m.Body, m.SentAtUtc }).FirstOrDefaultAsync();

        var unread = await db.StaffChatMessages.AsNoTracking()
            .CountAsync(m => m.StaffChatId == chat.Id && m.SenderUserId != who.UserId && m.SentAtUtc > read);

        return new StaffChatSummary
        {
            Id = chat.Id,
            Name = chat.Name,
            IsCommunity = chat.IsCommunity,
            MemberCount = members,
            HasMessages = last is not null,
            LastMessagePreview = last is null ? "" :
                last.Body.Length > PreviewLength ? last.Body[..PreviewLength] + "..." : last.Body,
            LastMessageAtUtc = DateTime.SpecifyKind(last?.SentAtUtc ?? chat.CreatedAtUtc, DateTimeKind.Utc),
            UnreadCount = unread
        };
    }

    // Loads the chat only for someone who belongs to it.
    private async Task<(StaffChat Chat, Who Who, List<(string UserId, string Name, string Role)> Members)>
        OpenAsync(ApplicationDbContext db, int id)
    {
        var who = await WhoAsync() ?? throw new UnauthorizedAccessException();
        var chat = await db.StaffChats.SingleOrDefaultAsync(c => c.Id == id) ?? throw new KeyNotFoundException();
        if (chat.IsCommunity)
        {
            if (!who.InCommunity) throw new KeyNotFoundException();
            return (chat, who, await CommunityMembersAsync(db));
        }

        if (chat.WorkspaceId is not { } workspaceId || !(await WorkspacesAsync(db, who)).Contains(workspaceId))
            throw new KeyNotFoundException();
        return (chat, who, await MembersAsync(db, workspaceId));
    }

    public async Task<StaffChatDetails> GetChatAsync(int id)
    {
        await using var db = await contextFactory.CreateDbContextAsync();
        var (chat, who, members) = await OpenAsync(db, id);

        var messages = await db.StaffChatMessages.AsNoTracking()
            .Where(m => m.StaffChatId == id)
            .OrderByDescending(m => m.SentAtUtc).ThenByDescending(m => m.Id)
            .Take(MaxMessages)
            .Select(m => new { m.Id, m.SenderUserId, m.Body, m.SentAtUtc })
            .ToListAsync();
        messages.Reverse();

        var names = await db.Users.AsNoTracking()
            .Where(u => messages.Select(m => m.SenderUserId).Distinct().Contains(u.Id))
            .Select(u => new { u.Id, u.FullName, u.UserName }).ToListAsync();

        await MarkReadAsync(db, id, who.UserId);

        return new StaffChatDetails
        {
            Id = chat.Id,
            Name = chat.Name,
            IsCommunity = chat.IsCommunity,
            CanRename = chat.IsCommunity ? who.IsAdmin : who.IsTeacher,
            Members = members.Select(m => new StaffChatMember { Name = m.Name, Role = m.Role }).ToList(),
            Messages = messages.Select(m =>
            {
                var sender = names.FirstOrDefault(n => n.Id == m.SenderUserId);
                return new ConversationMessageItem
                {
                    Id = (int)m.Id,
                    SenderName = string.IsNullOrWhiteSpace(sender?.FullName) ? sender?.UserName ?? "Unknown user" : sender.FullName,
                    Body = m.Body,
                    SentAtUtc = DateTime.SpecifyKind(m.SentAtUtc, DateTimeKind.Utc),
                    IsMine = m.SenderUserId == who.UserId
                };
            }).ToList()
        };
    }

    private static async Task MarkReadAsync(ApplicationDbContext db, int chatId, string userId)
    {
        var read = await db.StaffChatReads.SingleOrDefaultAsync(r => r.StaffChatId == chatId && r.UserId == userId);
        if (read is null)
            db.StaffChatReads.Add(new StaffChatRead { StaffChatId = chatId, UserId = userId, LastReadAtUtc = DateTime.UtcNow });
        else
            read.LastReadAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    public async Task<ConversationMessageItem> SendAsync(int id, SendMessageRequest request)
    {
        var body = request.Body?.Trim() ?? "";
        if (body.Length == 0) throw new ValidationException("Message is required.");
        if (body.Length > ConversationLimits.MaxMessageLength)
            throw new ValidationException($"Message must be {ConversationLimits.MaxMessageLength} characters or fewer.");

        await using var db = await contextFactory.CreateDbContextAsync();
        var (chat, who, members) = await OpenAsync(db, id);

        var message = new StaffChatMessage { StaffChatId = id, SenderUserId = who.UserId, Body = body };
        db.StaffChatMessages.Add(message);
        await db.SaveChangesAsync();
        await MarkReadAsync(db, id, who.UserId);

        var me = members.FirstOrDefault(m => m.UserId == who.UserId).Name ?? "Me";
        foreach (var member in members.Where(m => m.UserId != who.UserId))
        {
            try
            {
                await notifications.CreateAsync(chat.WorkspaceId, member.UserId, NotificationType.Message,
                    chat.Name, $"{me}: {(body.Length > 80 ? body[..80] + "..." : body)}",
                    $"/conversations/staff/{chat.Id}");
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not notify a staff chat member");
            }
        }

        return new ConversationMessageItem
        {
            Id = (int)message.Id, SenderName = me, Body = body,
            SentAtUtc = DateTime.SpecifyKind(message.SentAtUtc, DateTimeKind.Utc), IsMine = true
        };
    }

    public async Task RenameAsync(int id, string name)
    {
        name = name?.Trim() ?? "";
        if (name.Length == 0 || name.Length > StaffChatLimits.MaxNameLength)
            throw new ValidationException($"Enter a name of 1 to {StaffChatLimits.MaxNameLength} characters.");

        await using var db = await contextFactory.CreateDbContextAsync();
        var (chat, who, _) = await OpenAsync(db, id);
        if (chat.IsCommunity ? !who.IsAdmin : !who.IsTeacher) throw new UnauthorizedAccessException();

        chat.Name = name;
        await db.SaveChangesAsync();
    }
}
