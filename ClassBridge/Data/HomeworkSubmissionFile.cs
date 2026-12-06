namespace ClassBridge.Models;

// A file a student attached to their homework submission. The bytes live
// on disk (see HomeworkFileStorage); only the metadata is in the database.
public class HomeworkSubmissionFile
{
    public int Id { get; set; }

    public int WorkspaceId { get; set; }

    public Workspace Workspace { get; set; } = null!;

    public int SubmissionId { get; set; }

    public HomeworkSubmission Submission { get; set; } = null!;

    // The student's own file name, for display and for the download.
    public string FileName { get; set; } = string.Empty;

    public string ContentType { get; set; } = string.Empty;

    public long SizeBytes { get; set; }

    // A random name on disk; the original name is never used there.
    public string StoredFileName { get; set; } = string.Empty;

    public DateTime UploadedAtUtc { get; set; } = DateTime.UtcNow;
}
