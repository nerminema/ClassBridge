using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Models;

public class Conversation
{
    public int Id { get; set; }

    public int WorkspaceId { get; set; }

    // Teacher or assistant who started the conversation.
    [MaxLength(450)]
    public string StaffUserId { get; set; } = string.Empty;

    // Student or parent account on the other side.
    [MaxLength(450)]
    public string ParticipantUserId { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime LastMessageAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? StaffLastReadAtUtc { get; set; }

    public DateTime? ParticipantLastReadAtUtc { get; set; }

    public List<ConversationMessage> Messages { get; set; } = [];
}