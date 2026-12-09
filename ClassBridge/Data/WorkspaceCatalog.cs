namespace ClassBridge.Models;

// A subject taught in a teacher's workspace (Math, Physics...). Groups
// can be tagged with one.
public class Subject
{
    public int Id { get; set; }

    public int WorkspaceId { get; set; }

    public Workspace Workspace { get; set; } = null!;

    public string Name { get; set; } = string.Empty;

    // Optional short code, e.g. "MATH".
    public string? Code { get; set; }

    // Archived subjects stay on their groups but leave the pickers.
    public bool IsArchived { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? UpdatedAtUtc { get; set; }
}

// An academic term (e.g. "2026/27 Term 1") with its dates.
public class AcademicTerm
{
    public int Id { get; set; }

    public int WorkspaceId { get; set; }

    public Workspace Workspace { get; set; } = null!;

    public string Name { get; set; } = string.Empty;

    public DateOnly StartsOn { get; set; }

    public DateOnly EndsOn { get; set; }

    public bool IsArchived { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? UpdatedAtUtc { get; set; }
}

// One sensitive change made inside a workspace: who, when, what.
// Rows are only ever added.
public class WorkspaceAuditEntry
{
    public long Id { get; set; }

    public int WorkspaceId { get; set; }

    public string ActorUserId { get; set; } = string.Empty;

    // e.g. "student.archive", "member.ban".
    public string Action { get; set; } = string.Empty;

    // e.g. "Student", "Group", "Member".
    public string TargetType { get; set; } = string.Empty;

    public string? TargetId { get; set; }

    // The name at the time, so the log still reads well after renames.
    public string? TargetName { get; set; }

    public string? Details { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
