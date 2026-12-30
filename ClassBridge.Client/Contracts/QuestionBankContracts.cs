using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Client.Contracts;

public sealed class BankItemDetails
{
    public int Id { get; set; }

    public int LessonId { get; set; }

    // The question's number inside its lesson.
    public int Number { get; set; }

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

// A lesson whose question bank can be used to build a quiz.
public sealed class BankLessonOption
{
    public int LessonId { get; set; }

    public string Title { get; set; } = string.Empty;

    public int? GroupId { get; set; }

    public string? GroupName { get; set; }

    // Questions that are not in the quiz yet.
    public int Available { get; set; }
}

public sealed class AddBankQuestionsRequest
{
    [Range(1, int.MaxValue, ErrorMessage = "Choose a lesson.")]
    public int LessonId { get; set; }

    [Range(1, 100, ErrorMessage = "Choose between 1 and 100 questions.")]
    public int Count { get; set; } = 5;
}

// One bar of the "most missed questions" graph.
public sealed class MissedQuestion
{
    public string Text { get; set; } = string.Empty;

    // Null when the question was typed straight into a quiz.
    public int? LessonId { get; set; }

    public string? LessonTitle { get; set; }

    public int? BankNumber { get; set; }

    // The newest quiz the question was used in.
    public int QuizId { get; set; }

    public string QuizTitle { get; set; } = string.Empty;

    public int QuizCount { get; set; }

    // Different students who finished a quiz with this question.
    public int StudentCount { get; set; }

    public int WrongCount { get; set; }

    public int AnswerCount { get; set; }
}
