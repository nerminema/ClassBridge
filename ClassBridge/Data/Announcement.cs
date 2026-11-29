namespace ClassBridge.Models;

public class Announcement
{
    public int Id { get; set; }

    public int WorkspaceId { get; set; }
    public Workspace Workspace { get; set; } = null!;

    // Null means the announcement is for all groups.
    // Plain number for now: no FK until Sherif's Groups table exists.
    public int? GroupId { get; set; }

    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;

    public bool IsPublished { get; set; }
    public DateTime? PublishedAtUtc { get; set; }

    // Soft delete: archived announcements are hidden from the list.
    public bool IsArchived { get; set; }

    public string? CreatedByUserId { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}