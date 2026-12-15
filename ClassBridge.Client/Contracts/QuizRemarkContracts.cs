namespace ClassBridge.Client.Contracts;

// Marking a quiz's submitted attempts again with the current rules and
// questions. First shown as a check, then applied.
public sealed class QuizRemarkResult
{
    // False for the check, true once the new marks are saved.
    public bool Applied { get; set; }

    // Submitted attempts looked at.
    public int Checked { get; set; }

    // Only the attempts whose mark or status changes.
    public List<QuizRemarkChange> Changes { get; set; } = [];
}

public sealed class QuizRemarkChange
{
    public int AttemptId { get; set; }

    public string StudentName { get; set; } = string.Empty;

    public int AttemptNumber { get; set; }

    public decimal MaxScore { get; set; }

    // Null while the attempt waits for marking.
    public decimal? OldScore { get; set; }

    public decimal? NewScore { get; set; }

    public AttemptStatus OldStatus { get; set; }

    public AttemptStatus NewStatus { get; set; }

    // Students already see this result.
    public bool Published { get; set; }
}
