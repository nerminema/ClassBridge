namespace ClassBridge.Client.Contracts;

public enum DeliveryChannel
{
    InApp = 0,
    Email = 1
}

public enum DeliveryStatus
{
    Pending = 0,
    Sent = 1,
    Failed = 2
}

public class NotificationDeliveryItem
{
    public int Id { get; set; }
    public NotificationType Type { get; set; }
    public DeliveryChannel Channel { get; set; }
    public DeliveryStatus Status { get; set; }
    public string? RecipientEmail { get; set; }
    public string Title { get; set; } = string.Empty;
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? LastAttemptAtUtc { get; set; }
    public DateTime? SentAtUtc { get; set; }

    // True for failed emails that have not used all their attempts.
    public bool CanRetry { get; set; }
}

public class NotificationDeliveryListResponse
{
    public List<NotificationDeliveryItem> Items { get; set; } = [];
    public int TotalCount { get; set; }

    // All failed deliveries of the workspace, regardless of the filter.
    public int FailedCount { get; set; }

    public int Page { get; set; }
    public int PageSize { get; set; }
}