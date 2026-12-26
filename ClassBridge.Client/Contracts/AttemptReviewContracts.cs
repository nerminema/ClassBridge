namespace ClassBridge.Client.Contracts;

// The format of QuizAttemptAnswer.AnswerJson. SCR-50 must save this shape.
public sealed class QuizAnswerData
{
    public List<int> OptionIds { get; set; } = [];          // choice, true/false
    public string? Text { get; set; }                       // fill blank, written
    public Dictionary<int, string> Matches { get; set; } = []; // matching
    public List<int> Order { get; set; } = [];              // ordering (option ids)
}

public sealed class AttemptReviewDetails
{
    public int AttemptId { get; set; }
    public int QuizId { get; set; }
    public string QuizTitle { get; set; } = string.Empty;
    public string StudentName { get; set; } = string.Empty;
    public string StudentCode { get; set; } = string.Empty;
    public int AttemptNumber { get; set; }
    public AttemptStatus Status { get; set; }
    public decimal MaxScore { get; set; }
    public decimal? Score { get; set; }
    public bool? Passed { get; set; }
    public int LeaveCount { get; set; }
    public int AwaySeconds { get; set; }
    public bool Flagged { get; set; }
    public bool CameraRequired { get; set; }
    public int RecordedSeconds { get; set; }
    public List<ReviewAnswer> Answers { get; set; } = [];
}

public sealed class ReviewAnswer
{
    public int QuestionId { get; set; }
    public string QuestionText { get; set; } = string.Empty;
    public decimal Points { get; set; }
    public string StudentAnswer { get; set; } = string.Empty;
    public string CorrectAnswer { get; set; } = string.Empty;
    public bool NeedsMark { get; set; }
    public decimal? PointsAwarded { get; set; }
    public string? Feedback { get; set; }
}

public sealed class SaveMarksRequest
{
    public List<AnswerMark> Marks { get; set; } = [];
}

public sealed class AnswerMark
{
    public int QuestionId { get; set; }
    public decimal? Points { get; set; }
    public string? Feedback { get; set; }
}