using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Client.Contracts;

public enum SubmissionStatus
{
    Pending = 0,
    Submitted = 1,
    Late = 2,
    Missing = 3
}

public sealed class SubmissionListItem
{
    public int StudentId { get; set; }

    public string StudentCode { get; set; } = string.Empty;

    public string StudentName { get; set; } = string.Empty;

    public SubmissionStatus Status { get; set; }

    public DateTime? SubmittedAtUtc { get; set; }

    public decimal? Score { get; set; }
}

public sealed class AssignmentSubmissionsResponse
{
    public int AssignmentId { get; set; }

    public string AssignmentTitle { get; set; } = string.Empty;

    public DateTime DueAtUtc { get; set; }

    public decimal MaxScore { get; set; }

    public int SubmittedCount { get; set; }

    public int LateCount { get; set; }

    public int MissingCount { get; set; }

    public int PendingCount { get; set; }

    public List<SubmissionListItem> Items { get; set; } = [];
}

public sealed class SubmissionDetails
{
    public int AssignmentId { get; set; }

    public string AssignmentTitle { get; set; } = string.Empty;

    public DateTime DueAtUtc { get; set; }

    public decimal MaxScore { get; set; }

    public bool AllowLateSubmissions { get; set; }

    public int LatePenaltyPercent { get; set; }

    public int StudentId { get; set; }

    public string StudentCode { get; set; } = string.Empty;

    public string StudentName { get; set; } = string.Empty;

    public SubmissionStatus Status { get; set; }

    public DateTime? SubmittedAtUtc { get; set; }

    public string ResponseText { get; set; } = string.Empty;

    public List<HomeworkFileInfo> Files { get; set; } = [];

    public decimal? Score { get; set; }

    public string? TeacherFeedback { get; set; }

    public DateTime? GradedAtUtc { get; set; }

    // When the student first saw the grade; null while it is hidden.
    public DateTime? PublishedAtUtc { get; set; }

    // The student's answers on the pages, for homework done in an ebook.
    public int? EbookAttemptId { get; set; }
}

public sealed class GradeSubmissionRequest
{
    // Show the grade to the student at once. Teachers only.
    public bool Publish { get; set; }

    [Range(typeof(decimal), "0", "1000",
        ErrorMessage = "Score must be between 0 and 1000.")]
    public decimal? Score { get; set; }

    [StringLength(4000,
        ErrorMessage = "Feedback cannot exceed 4000 characters.")]
    public string? Feedback { get; set; }
}