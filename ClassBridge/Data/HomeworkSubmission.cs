namespace ClassBridge.Models;

public class HomeworkSubmission
{
    public int Id { get; set; }

    public int WorkspaceId { get; set; }

    public Workspace Workspace { get; set; } = null!;

    public int AssignmentId { get; set; }

    public Assignment Assignment { get; set; } = null!;

    public int StudentId { get; set; }

    public Student Student { get; set; } = null!;

    public string? GoogleResponseKey { get; set; }
    public string ResponseText { get; set; } = string.Empty;

    public DateTime SubmittedAtUtc { get; set; }

    // Set by the teacher when grading (null = not graded yet).
    public decimal? Score { get; set; }

    public string? TeacherFeedback { get; set; }

    public DateTime? GradedAtUtc { get; set; }

    public DateTime? PublishedAtUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? UpdatedAtUtc { get; set; }

    public List<HomeworkSubmissionFile> Files { get; set; } = [];
}