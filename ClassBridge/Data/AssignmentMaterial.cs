using ClassBridge.Data;

namespace ClassBridge.Models;

// A reference file a teacher attaches to an assignment (a worksheet, a
// reading, and the like) - separate from HomeworkSubmissionFile, which is
// what a student hands back.
public class AssignmentMaterial
{
    public int Id { get; set; }

    public int WorkspaceId { get; set; }

    public Workspace Workspace { get; set; } = null!;

    public int AssignmentId { get; set; }

    public Assignment Assignment { get; set; } = null!;

    public string Title { get; set; } = string.Empty;

    // The original name of the uploaded file.
    public string FileName { get; set; } = string.Empty;

    public string ContentType { get; set; } = string.Empty;

    public long SizeBytes { get; set; }

    // The name of the file in the database (see DbFileStore).
    public string StoredFileName { get; set; } = string.Empty;

    public DateTime UploadedAtUtc { get; set; } = DateTime.UtcNow;

    public string? UploadedByUserId { get; set; }

    public ApplicationUser? UploadedByUser { get; set; }
}
