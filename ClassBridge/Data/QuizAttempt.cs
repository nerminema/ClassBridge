using ClassBridge.Client.Contracts;

namespace ClassBridge.Models;

public class QuizAttempt
{
    public int Id { get; set; }

    public int WorkspaceId { get; set; }

    public Workspace Workspace { get; set; } = null!;

    public int QuizId { get; set; }

    public Quiz Quiz { get; set; } = null!;

    public int StudentId { get; set; }

    public Student Student { get; set; } = null!;

    public int AttemptNumber { get; set; }

    public AttemptStatus Status { get; set; }

    public DateTime StartedAtUtc { get; set; }

    public DateTime? SubmittedAtUtc { get; set; }

    // Total points of the quiz when the attempt started.
    public decimal MaxScore { get; set; }

    // Final score. Null until every answer is marked.
    public decimal? Score { get; set; }

    // Copied from the quiz when the attempt starts, so that later
    // changes to the quiz do not change old results.
    public decimal PassingPercent { get; set; }

    public DateTime? GradedAtUtc { get; set; }

    public DateTime? PublishedAtUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? UpdatedAtUtc { get; set; }

    public List<QuizAttemptAnswer> Answers { get; set; } = [];
}

public class QuizAttemptAnswer
{
    public int Id { get; set; }

    public int AttemptId { get; set; }

    public QuizAttempt Attempt { get; set; } = null!;

    public int QuestionId { get; set; }

    public QuizQuestion Question { get; set; } = null!;

    // The student's answer as JSON text, so every question type fits.
    public string AnswerJson { get; set; } = string.Empty;

    // Null until the answer is marked.
    public decimal? PointsAwarded { get; set; }

    public string? TeacherFeedback { get; set; }
}