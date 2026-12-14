using ClassBridge.Client.Contracts;

namespace ClassBridge.Models;

public class Notification
{
    public int Id { get; set; }

    // Null when no teacher is involved, e.g. a child asking to be linked.
    public int? WorkspaceId { get; set; }
    public Workspace? Workspace { get; set; }

    // The account that receives (and reads) the notification.
    public string RecipientUserId { get; set; } = string.Empty;

    public NotificationType Type { get; set; }

    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;

    // Relative link inside the app. Never an external address.
    public string? LinkUrl { get; set; }

    public bool IsRead { get; set; }
    public DateTime? ReadAtUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}