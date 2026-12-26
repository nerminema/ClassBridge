namespace ClassBridge.Models;

public class Student
{
    public int Id { get; set; }

    public int WorkspaceId { get; set; }

    public Workspace Workspace { get; set; } = null!;

    public string StudentCode { get; set; } = string.Empty;

    public string FullName { get; set; } = string.Empty;

    public string? Email { get; set; }

    public string? PhoneNumber { get; set; }

    public DateOnly? DateOfBirth { get; set; }

    // A student profile can exist before a login account is created.
    public string? UserId { get; set; }

    public WorkspaceMember? AccountMembership { get; set; }

    public bool IsArchived { get; set; }

    // Raised when a quiz attempt is flagged; only the teacher removes it.
    public DateTime? FlaggedAtUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? UpdatedAtUtc { get; set; }
}