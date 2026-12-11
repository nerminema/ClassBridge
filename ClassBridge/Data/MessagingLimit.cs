using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Models;

// One row per workspace with UserId = null is the default daily limit.
// A row with a UserId is an exception for that student or parent.
public class MessagingLimit
{
    public int Id { get; set; }

    public int WorkspaceId { get; set; }

    [MaxLength(450)]
    public string? UserId { get; set; }

    // 0 means the user cannot send messages.
    public int DailyLimit { get; set; }

    [MaxLength(450)]
    public string UpdatedByUserId { get; set; } = string.Empty;

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}