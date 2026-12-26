namespace ClassBridge.Models;

public class Quiz
{
    public int Id { get; set; }

    public int WorkspaceId { get; set; }

    public Workspace Workspace { get; set; } = null!;

    // Null means every student in the workspace may take the quiz.
    public int? GroupId { get; set; }

    public Group? Group { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public DateTime AvailableFromUtc { get; set; }

    public DateTime AvailableUntilUtc { get; set; }

    public int DurationMinutes { get; set; }

    // Null means there is no limit on the number of attempts.
    public int? MaxAttempts { get; set; }

    // Passing score as a percentage (0 to 100), set per quiz.
    public decimal PassingPercent { get; set; }

    public bool IsPublished { get; set; }

    // Who marks written answers and when results are published.
    public ClassBridge.Client.Contracts.QuizMarking Marking { get; set; }

    // "Open camera": students are recorded while they take it.
    public bool CameraRequired { get; set; }

    public bool IsArchived { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? UpdatedAtUtc { get; set; }
}