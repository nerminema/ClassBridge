using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Models;

public class ConversationMessage
{
    public int Id { get; set; }

    public int ConversationId { get; set; }

    public Conversation Conversation { get; set; } = null!;

    [MaxLength(450)]
    public string SenderUserId { get; set; } = string.Empty;

    [MaxLength(2000)]
    public string Body { get; set; } = string.Empty;

    public DateTime SentAtUtc { get; set; } = DateTime.UtcNow;
}