namespace ClassBridge.Client.Contracts;

public sealed class BankItemDetails
{
    public int Id { get; set; }

    public int LessonId { get; set; }

    public QuestionType Type { get; set; }

    public string Text { get; set; } = string.Empty;

    // The default points, which can be changed when a quiz is built.
    public decimal Points { get; set; }

    public string? ModelAnswer { get; set; }

    public List<QuestionOptionDto> Options { get; set; } = [];
}

public sealed class BankTypeCount
{
    public QuestionType Type { get; set; }

    public int Count { get; set; }
}

public sealed class QuestionBankResponse
{
    public int LessonId { get; set; }

    public string LessonTitle { get; set; } = string.Empty;

    public int TotalCount { get; set; }

    public List<BankTypeCount> Counts { get; set; } = [];

    public List<BankItemDetails> Items { get; set; } = [];
}