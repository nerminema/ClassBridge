namespace ClassBridge.Models;

public class Assignment
{
    public int Id { get; set; }

    public int WorkspaceId { get; set; }

    public Workspace Workspace { get; set; } = null!;

    // Null means every student in the workspace gets the homework.
    public int? GroupId { get; set; }

    public Group? Group { get; set; }

    public string Title { get; set; } = string.Empty;

    public string? GoogleFormId { get; set; }
    public string? GoogleTeacherId { get; set; }
    public string Instructions { get; set; } = string.Empty;

    public DateTime DueAtUtc { get; set; }

    public decimal MaxScore { get; set; }

    public bool AllowLateSubmissions { get; set; }

    // Percentage deducted from the score for late work (0 to 100).
    public int LatePenaltyPercent { get; set; }

    public bool IsPublished { get; set; }

    public bool IsArchived { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? UpdatedAtUtc { get; set; }
}
