namespace ClassBridge.Client.Contracts;

public sealed class QuizPreview
{
    public QuizDetails Quiz { get; set; } = new();

    public List<QuestionDetails> Questions { get; set; } = [];

    public decimal TotalPoints { get; set; }

    // Reasons that stop the quiz from being published.
    public List<string> Issues { get; set; } = [];

    public bool CanPublish { get; set; }

    public bool CanUnpublish { get; set; }
}