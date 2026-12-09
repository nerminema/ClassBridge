using ClassBridge.Client.Contracts;

namespace ClassBridge.Models;

public class QuizQuestion
{
    public int Id { get; set; }

    public int WorkspaceId { get; set; }

    public Workspace Workspace { get; set; } = null!;

    public int QuizId { get; set; }

    public Quiz Quiz { get; set; } = null!;

    public QuestionType Type { get; set; }

    public string Text { get; set; } = string.Empty;

    public decimal Points { get; set; }

    // The bank question this one was copied from (null for manual questions).
    public int? BankItemId { get; set; }

    public int SortOrder { get; set; }

    // For written questions only. Visible to the teacher only.
    public string? ModelAnswer { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? UpdatedAtUtc { get; set; }

    public List<QuizQuestionOption> Options { get; set; } = [];
}

public class QuizQuestionOption
{
    public int Id { get; set; }

    public int QuestionId { get; set; }

    public QuizQuestion Question { get; set; } = null!;

    // Choice text, accepted answer, left side of a pair,
    // or an item of the ordering list.
    public string Text { get; set; } = string.Empty;

    // Right side of a pair (matching questions only).
    public string? MatchText { get; set; }

    public bool IsCorrect { get; set; }

    // For ordering questions this is the correct position.
    public int SortOrder { get; set; }
}