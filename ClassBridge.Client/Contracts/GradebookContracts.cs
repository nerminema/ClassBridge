namespace ClassBridge.Client.Contracts;

public sealed class GradebookRow
{
    public int RecordId { get; set; }

    public bool IsPublished { get; set; }

    public int StudentId { get; set; }

    public string StudentCode { get; set; } = string.Empty;

    public string StudentName { get; set; } = string.Empty;

    // Quiz or Homework.
    public string Type { get; set; } = string.Empty;

    public int AssessmentId { get; set; }

    public string Title { get; set; } = string.Empty;

    public bool IsGraded { get; set; }

    public decimal? Score { get; set; }

    public decimal MaxScore { get; set; }

    public DateTime SubmittedAtUtc { get; set; }

    public bool IsLate { get; set; }

    public string Link { get; set; } = string.Empty;
}