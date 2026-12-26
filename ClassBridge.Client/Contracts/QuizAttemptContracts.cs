namespace ClassBridge.Client.Contracts;

public enum AttemptSummaryState
{
    NotStarted = 0,
    InProgress = 1,
    AwaitingMarking = 2,
    Passed = 3,
    RetakeAvailable = 4,
    NoAttemptsLeft = 5,
    QuizClosed = 6
}

public sealed class AttemptListItem
{
    public int AttemptId { get; set; }

    public int AttemptNumber { get; set; }

    public AttemptStatus Status { get; set; }

    public DateTime StartedAtUtc { get; set; }

    public DateTime? SubmittedAtUtc { get; set; }

    public decimal MaxScore { get; set; }

    public decimal? Score { get; set; }

    public decimal? Percent { get; set; }

    public bool? Passed { get; set; }

    // The leave record of the attempt.
    public int LeaveCount { get; set; }

    public int AwaySeconds { get; set; }

    public bool Flagged { get; set; }

    // Open camera quizzes: whether this attempt is recorded, and how much
    // of it has reached the server.
    public bool CameraRequired { get; set; }

    public int RecordedSeconds { get; set; }
}

public sealed class StudentAttemptsRow
{
    public int StudentId { get; set; }

    public string StudentCode { get; set; } = string.Empty;

    public string StudentName { get; set; } = string.Empty;

    public AttemptSummaryState State { get; set; }

    public decimal? BestScore { get; set; }

    public decimal? BestPercent { get; set; }

    public List<AttemptListItem> Attempts { get; set; } = [];
}

public sealed class QuizAttemptsResponse
{
    public int QuizId { get; set; }

    public string QuizTitle { get; set; } = string.Empty;

    public int? MaxAttempts { get; set; }

    public decimal PassingPercent { get; set; }

    public int NotStartedCount { get; set; }

    public int InProgressCount { get; set; }

    public int AwaitingMarkingCount { get; set; }

    public int PassedCount { get; set; }

    public int RetakeAvailableCount { get; set; }

    public int FailedCount { get; set; }

    public List<StudentAttemptsRow> Students { get; set; } = [];
}