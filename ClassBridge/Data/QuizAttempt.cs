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

    // Times the student left the page while the attempt ran (another tab,
    // app, window or page), and for how long in all.
    public int LeaveCount { get; set; }

    public int AwaySeconds { get; set; }

    // Set while the student is still away; cleared on their return.
    public DateTime? AwaySinceUtc { get; set; }

    // The page's name for the last departure, so none is counted twice.
    public long? LastLeaveKey { get; set; }

    // Flagged for leaving the quiz more than once.
    public DateTime? FlaggedAtUtc { get; set; }

    // Copied from the quiz at the start: this attempt is taken on camera.
    public bool CameraRequired { get; set; }

    public List<QuizAttemptAnswer> Answers { get; set; } = [];
}

// One run of the camera recorder during an attempt. A reload or a camera
// that stopped starts another. The video itself is a file on the server's
// disk (QuizRecordingFiles); this row is what is known about it.
public class QuizRecording
{
    public int Id { get; set; }

    public int AttemptId { get; set; }

    public QuizAttempt Attempt { get; set; } = null!;

    // The page's name for this run, so its pieces join one file.
    public long Key { get; set; }

    // "video/webm" or "video/mp4".
    public string ContentType { get; set; } = string.Empty;

    public long Bytes { get; set; }

    public int DurationMs { get; set; }

    public DateTime StartedAtUtc { get; set; }

    public DateTime UpdatedAtUtc { get; set; }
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