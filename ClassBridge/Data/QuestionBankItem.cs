using ClassBridge.Client.Contracts;

namespace ClassBridge.Models;

public class QuestionBankItem
{
    public int Id { get; set; }

    public int WorkspaceId { get; set; }

    public Workspace Workspace { get; set; } = null!;

    public int LessonId { get; set; }

    public Lesson Lesson { get; set; } = null!;

    // The question's number inside its lesson. Never changes and is never
    // given to another question, even after this one is removed.
    public int Number { get; set; }

    public QuestionType Type { get; set; }

    public string Text { get; set; } = string.Empty;

    public decimal DefaultPoints { get; set; } = 1;

    // For written questions only. Visible to the teacher only.
    public string? ModelAnswer { get; set; }

    public bool IsArchived { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? UpdatedAtUtc { get; set; }

    public List<QuestionBankOption> Options { get; set; } = [];
}

public class QuestionBankOption
{
    public int Id { get; set; }

    public int ItemId { get; set; }

    public QuestionBankItem Item { get; set; } = null!;

    public string Text { get; set; } = string.Empty;

    // Right side of a pair (matching questions only).
    public string? MatchText { get; set; }

    public bool IsCorrect { get; set; }

    public int SortOrder { get; set; }
}