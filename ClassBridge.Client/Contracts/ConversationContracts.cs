using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Client.Contracts;

public static class ConversationLimits
{
    public const int MaxMessageLength = 2000;
}

// One row in the inbox (SCR-68).
public class ConversationItem
{
    public int Id { get; set; }

    public string OtherUserId { get; set; } = string.Empty;

    public string OtherName { get; set; } = string.Empty;

    // Teacher, Assistant, Student or Parent.
    public string OtherRole { get; set; } = string.Empty;

    public string LastMessagePreview { get; set; } = string.Empty;

    public DateTime LastMessageAtUtc { get; set; }

    public int UnreadCount { get; set; }
}

public class ConversationListResponse
{
    public List<ConversationItem> Items { get; set; } = [];

    public int TotalUnread { get; set; }
}

public class ConversationMessageItem
{
    public int Id { get; set; }

    public string SenderName { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    public DateTime SentAtUtc { get; set; }

    public bool IsMine { get; set; }
}

// Conversation screen (SCR-69).
public class ConversationDetails
{
    public int Id { get; set; }

    public string OtherName { get; set; } = string.Empty;

    public string OtherRole { get; set; } = string.Empty;

    public List<ConversationMessageItem> Messages { get; set; } = [];
}

// A person the teacher or assistant can start a conversation with.
public class ConversationRecipient
{
    public string UserId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Role { get; set; } = string.Empty;

    // For example "Parent of Ahmed".
    public string? Detail { get; set; }
}

public class StartConversationRequest
{
    [Required]
    public string RecipientUserId { get; set; } = string.Empty;

    [Required(ErrorMessage = "Message is required.")]
    [StringLength(ConversationLimits.MaxMessageLength)]
    public string Message { get; set; } = string.Empty;
}

// The "Teachers and assistants" page for parents: one group a child is in.
public class FamilyStaffGroup
{
    public int GroupId { get; set; }

    public string GroupName { get; set; } = string.Empty;

    public string? SubjectName { get; set; }

    // The parent's children in this group.
    public List<string> Children { get; set; } = [];

    // The teacher first, then the assistants.
    public List<FamilyStaffMember> Staff { get; set; } = [];
}

public class FamilyStaffMember
{
    public string UserId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    // Teacher or Assistant.
    public string Role { get; set; } = string.Empty;

    // The parent's conversation with them, when there is one.
    public int? ConversationId { get; set; }
}

public class SendMessageRequest
{
    [Required(ErrorMessage = "Message is required.")]
    [StringLength(ConversationLimits.MaxMessageLength)]
    public string Body { get; set; } = string.Empty;
}