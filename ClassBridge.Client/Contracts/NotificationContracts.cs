namespace ClassBridge.Client.Contracts;

public enum NotificationType
{
    General = 0,
    Announcement = 1,
    Attendance = 2,
    Message = 3,
    Complaint = 4,
    System = 5
}

public enum NotificationFilter
{
    All = 0,
    Unread = 1
}

public class NotificationItem
{
    public int Id { get; set; }
    public NotificationType Type { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;

    // A page inside the app (for example "/announcements"), or null.
    public string? LinkUrl { get; set; }

    public bool IsRead { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? ReadAtUtc { get; set; }
}

public class NotificationListResponse
{
    public List<NotificationItem> Items { get; set; } = [];
    public int TotalCount { get; set; }

    // All unread notifications of the user, not only this page.
    public int UnreadCount { get; set; }

    public int Page { get; set; }
    public int PageSize { get; set; }
}