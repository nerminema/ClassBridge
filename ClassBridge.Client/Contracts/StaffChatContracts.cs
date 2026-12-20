namespace ClassBridge.Client.Contracts;

public static class StaffChatLimits
{
    public const int MaxNameLength = 60;
}

// One row in the message list.
public class StaffChatSummary
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public int MemberCount { get; set; }

    public string LastMessagePreview { get; set; } = string.Empty;

    // The chat's creation time when nobody has written yet.
    public DateTime LastMessageAtUtc { get; set; }

    public int UnreadCount { get; set; }

    public bool HasMessages { get; set; }

    // The ClassBridge Community chat of teachers and admins.
    public bool IsCommunity { get; set; }
}

public class StaffChatMember
{
    public string Name { get; set; } = string.Empty;

    // Teacher or Assistant.
    public string Role { get; set; } = string.Empty;
}

public class StaffChatDetails
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    // Only the teacher can rename the chat.
    public bool CanRename { get; set; }

    public bool IsCommunity { get; set; }

    public List<StaffChatMember> Members { get; set; } = [];

    public List<ConversationMessageItem> Messages { get; set; } = [];
}
