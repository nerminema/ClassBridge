namespace ClassBridge.Models;

public class Lesson
{
    public int Id { get; set; }

    public int WorkspaceId { get; set; }

    public Workspace Workspace { get; set; } = null!;

    // Temporary: no foreign key until the Groups table exists.
    public int GroupId { get; set; }

    // Optional link to the session where the lesson is taught.
    public int? SessionId { get; set; }

    public ClassSession? Session { get; set; }

    public string Title { get; set; } = string.Empty;

    // Written manually by the teacher.
    public string? Summary { get; set; }

    public bool IsArchived { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? UpdatedAtUtc { get; set; }

    public ICollection<LessonMaterial> Materials { get; set; }
        = new List<LessonMaterial>();
}