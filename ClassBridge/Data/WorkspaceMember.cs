using ClassBridge.Data;

namespace ClassBridge.Models;

public class WorkspaceMember
{
    public int WorkspaceId { get; set; }

    public Workspace Workspace { get; set; } = null!;

    public string UserId { get; set; } = string.Empty;

    public ApplicationUser User { get; set; } = null!;

    public bool IsActive { get; set; } = true;

    public DateTime JoinedAtUtc { get; set; } = DateTime.UtcNow;
}