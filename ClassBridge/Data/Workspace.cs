using ClassBridge.Data;

namespace ClassBridge.Models;

public class Workspace
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string OwnerUserId { get; set; } = string.Empty;

    public ApplicationUser OwnerUser { get; set; } = null!;

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public ICollection<WorkspaceMember> Members { get; set; }
        = new List<WorkspaceMember>();

    public ICollection<Student> Students { get; set; }
        = new List<Student>();
}