using ClassBridge.Client.Contracts;

namespace ClassBridge.Models;

public class NotificationDelivery
{
    public int Id { get; set; }

    public int WorkspaceId { get; set; }
    public Workspace Workspace { get; set; } = null!;

    // Null when no in-app notification exists (for example, email only).
    public int? NotificationId { get; set; }

    public string RecipientUserId { get; set; } = string.Empty;

    // The address used at sending time. Null when the user has no email.
    public string? RecipientEmail { get; set; }

    public NotificationType Type { get; set; }
    public DeliveryChannel Channel { get; set; }
    public DeliveryStatus Status { get; set; }

    // Copies of the content, so a failed email can be sent again.
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;

    public int Attempts { get; set; }
    public string? LastError { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastAttemptAtUtc { get; set; }
    public DateTime? SentAtUtc { get; set; }
} 