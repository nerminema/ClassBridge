namespace ClassBridge.Models;

public enum SessionStatus
{
    Scheduled = 0,
    Cancelled = 1
}

public class ClassSession
{
    public int Id { get; set; }

    public int WorkspaceId { get; set; }

    public Workspace Workspace { get; set; } = null!;

    // Temporary: no foreign key until the Groups table exists.
    public int GroupId { get; set; }

    public string Title { get; set; } = string.Empty;

    // Stored in UTC.
    public DateTime StartsAtUtc { get; set; }

    public DateTime EndsAtUtc { get; set; }

    public string? Location { get; set; }

    public string? Notes { get; set; }

    public SessionStatus Status { get; set; } = SessionStatus.Scheduled;

    public string? CancellationReason { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? UpdatedAtUtc { get; set; }
}