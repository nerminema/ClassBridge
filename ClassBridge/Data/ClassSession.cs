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

    // The group that attends the session. Null only for sessions created
    // before groups existed.
    public int? GroupId { get; set; }

    public Group? Group { get; set; }

    public string Title { get; set; } = string.Empty;

    // Stored in UTC.
    public DateTime StartsAtUtc { get; set; }

    public DateTime EndsAtUtc { get; set; }

    public string? Location { get; set; }

    public string? Notes { get; set; }

    public SessionStatus Status { get; set; } = SessionStatus.Scheduled;

    // Set on the sessions ClassBridge makes to hold a lesson's QR attendance
    // when the lesson is linked to no class of its own. They are attendance
    // only: not in the schedule and not announced.
    public int? AttendanceForLessonId { get; set; }

    public string? CancellationReason { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? UpdatedAtUtc { get; set; }
}