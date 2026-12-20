using ClassBridge.Data;

namespace ClassBridge.Models;

// The group chat of one teacher's workspace: the teacher and every assistant
// of the workspace's groups. Who belongs is worked out from the groups, so a
// new assistant is in the chat as soon as they are added to a group.
public class StaffChat
{
    public int Id { get; set; }

    // Empty for the one "ClassBridge Community" chat, shared by all teachers and admins.
    public int? WorkspaceId { get; set; }

    public Workspace? Workspace { get; set; }

    public bool IsCommunity { get; set; }

    // "Staff" until the teacher renames it.
    public string Name { get; set; } = "Staff";

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public ICollection<StaffChatMessage> Messages { get; set; } = new List<StaffChatMessage>();
}

public class StaffChatMessage
{
    public long Id { get; set; }

    public int StaffChatId { get; set; }

    public StaffChat Chat { get; set; } = null!;

    public string SenderUserId { get; set; } = string.Empty;

    public ApplicationUser Sender { get; set; } = null!;

    public string Body { get; set; } = string.Empty;

    public DateTime SentAtUtc { get; set; } = DateTime.UtcNow;
}

// When each member last opened the chat.
public class StaffChatRead
{
    public int StaffChatId { get; set; }

    public string UserId { get; set; } = string.Empty;

    public DateTime LastReadAtUtc { get; set; }
}
