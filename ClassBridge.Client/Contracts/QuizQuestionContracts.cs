using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Client.Contracts;

public sealed class QuestionOptionDto
{
    public string Text { get; set; } = string.Empty;

    // Right side of a pair (matching questions only).
    public string? MatchText { get; set; }

    public bool IsCorrect { get; set; }
}

public sealed class QuestionDetails
{
    public int Id { get; set; }

    public int QuizId { get; set; }

    public QuestionType Type { get; set; }

    public string Text { get; set; } = string.Empty;

    public decimal Points { get; set; }

    public int SortOrder { get; set; }

    public string? ModelAnswer { get; set; }

    public List<QuestionOptionDto> Options { get; set; } = [];
}

public sealed class QuizQuestionsResponse
{
    public int QuizId { get; set; }

    public string QuizTitle { get; set; } = string.Empty;

    public decimal TotalPoints { get; set; }

    public List<QuestionDetails> Questions { get; set; } = [];
}

public sealed class SaveQuestionRequest : IValidatableObject
{
    public QuestionType Type { get; set; } = QuestionType.SingleChoice;

    [Required(ErrorMessage = "Question text is required.")]
    [StringLength(4000,
        ErrorMessage = "Question text cannot exceed 4000 characters.")]
    public string Text { get; set; } = string.Empty;

    [Range(typeof(decimal), "0.01", "1000",
        ErrorMessage = "Points must be between 0.01 and 1000.")]
    public decimal Points { get; set; } = 1;

    [StringLength(4000,
        ErrorMessage = "Model answer cannot exceed 4000 characters.")]
    public string? ModelAnswer { get; set; }

    // True or false: the first option is True and the second is False.
    // Ordering: the list order is the correct order.
    public List<QuestionOptionDto> Options { get; set; } = [];

    public IEnumerable<ValidationResult> Validate(
        ValidationContext validationContext)
    {
        var error = GetError();

        if (error is not null)
        {
            yield return new ValidationResult(
                error,
                new[] { nameof(Options) });
        }
    }

    private string? GetError()
    {
        if (!Enum.IsDefined(Type))
        {
            return "Choose a valid question type.";
        }

        var options = Options ?? new List<QuestionOptionDto>();

        if (options.Any(option => string.IsNullOrWhiteSpace(option.Text)))
        {
            return "Every option needs text.";
        }

        if (options.Any(option =>
                option.Text.Length > 1000 ||
                (option.MatchText?.Length ?? 0) > 1000))
        {
            return "Option text cannot exceed 1000 characters.";
        }

        var correctCount = options.Count(option => option.IsCorrect);

        switch (Type)
        {
            case QuestionType.SingleChoice:
                if (options.Count is < 2 or > 6)
                {
                    return "Provide between 2 and 6 choices.";
                }

                if (correctCount != 1)
                {
                    return "Mark exactly one correct choice.";
                }

                break;

            case QuestionType.MultipleChoice:
                if (options.Count is < 2 or > 6)
                {
                    return "Provide between 2 and 6 choices.";
                }

                if (correctCount < 1)
                {
                    return "Mark at least one correct choice.";
                }

                break;

            case QuestionType.TrueFalse:
                if (options.Count != 2 || correctCount != 1)
                {
                    return "A true or false question needs exactly one correct answer.";
                }

                break;

            case QuestionType.FillBlank:
                if (options.Count is < 1 or > 10)
                {
                    return "Provide between 1 and 10 accepted answers.";
                }

                break;

            case QuestionType.Matching:
                if (options.Count is < 2 or > 10)
                {
                    return "Provide between 2 and 10 pairs.";
                }

                if (options.Any(option =>
                        string.IsNullOrWhiteSpace(option.MatchText)))
                {
                    return "Every pair needs both sides.";
                }

                break;

            case QuestionType.Ordering:
                if (options.Count is < 2 or > 10)
                {
                    return "Provide between 2 and 10 items to order.";
                }

                break;

            case QuestionType.Written:
                if (options.Count > 0)
                {
                    return "Written questions have no options.";
                }

                break;
        }

        return null;
    }
}