using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Client.Contracts;

// What a student sees of the work a teacher posts in a group: lessons
// with their materials, homework, and quizzes. These never carry the
// answers to a quiz or another student's work.

// ---- Lessons ----

public sealed class StudentLessonView
{
    public int Id { get; set; }

    public int GroupId { get; set; }

    public string Title { get; set; } = string.Empty;

    public string? Summary { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    // What the lesson costs on top of the group fee (0 = included).
    public decimal PriceEgp { get; set; }

    // False for a paid lesson the student has not bought: the summary
    // shows, the materials stay hidden until they pay.
    public bool IsUnlocked { get; set; } = true;

    // Published materials only, and only once unlocked.
    public List<StudentMaterialItem> Materials { get; set; } = [];

    // How many files wait behind the payment.
    public int LockedMaterialCount { get; set; }

    // Drawn over the lesson videos, so a recording shows whose it was.
    public string WatermarkText { get; set; } = string.Empty;
}

public sealed class StudentMaterialItem
{
    public int Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public string FileName { get; set; } = string.Empty;

    public string ContentType { get; set; } = string.Empty;

    public long SizeBytes { get; set; }

    // Lower-resolution encodes, highest first (e.g. "720p", "480p"), made
    // in the background after publishing. Empty until ready, or for
    // anything that isn't a video.
    public List<string> Qualities { get; set; } = [];

    // Set when the teacher published an interactive version of this PDF.
    public int? EbookId { get; set; }

    // PDF, images, plain text and common videos can open in the browser.
    public bool CanViewInBrowser =>
        ContentType == "application/pdf" ||
        ContentType == "text/plain" ||
        IsPlayableVideo ||
        ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);

    // Shown with a video player on the lesson page.
    public bool IsPlayableVideo =>
        ContentType is "video/mp4" or "video/webm" or "video/quicktime";
}

// ---- Homework ----

public sealed class StudentHomeworkView
{
    public int Id { get; set; }

    public int GroupId { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Instructions { get; set; } = string.Empty;

    // Set when the homework is done in an interactive ebook.
    public int? EbookId { get; set; }

    public DateTime DueAtUtc { get; set; }

    public decimal MaxScore { get; set; }

    public bool AllowLateSubmissions { get; set; }

    public int LatePenaltyPercent { get; set; }

    // Reference files the teacher attached (a worksheet, a reading).
    public List<AssignmentMaterialItem> Materials { get; set; } = [];

    public bool IsPastDue { get; set; }

    // False once the deadline passed (and late work is not allowed) or
    // the teacher already graded it.
    public bool CanSubmit { get; set; }

    // Why the student cannot submit, when CanSubmit is false.
    public string? CannotSubmitReason { get; set; }

    // The student's own submission, if there is one.
    public string? MyResponse { get; set; }

    public List<HomeworkFileInfo> MyFiles { get; set; } = [];

    public DateTime? SubmittedAtUtc { get; set; }

    public bool WasLate { get; set; }

    // The grade shows only after the teacher publishes it.
    public bool GradePublished { get; set; }

    public decimal? Score { get; set; }

    public string? Feedback { get; set; }
}

// Limits for the files a student attaches to homework.
public static class HomeworkFileLimits
{
    public const int MaxFiles = 5;

    public const long MaxFileBytes = 10 * 1024 * 1024; // 10 MB each

    public static readonly string[] AllowedExtensions =
    [
        ".pdf", ".doc", ".docx", ".ppt", ".pptx",
        ".xls", ".xlsx", ".txt", ".csv",
        ".png", ".jpg", ".jpeg", ".gif", ".webp",
        ".zip"
    ];

    public static string AcceptAttribute =>
        string.Join(",", AllowedExtensions);
}

public sealed class HomeworkFileInfo
{
    public int Id { get; set; }

    public string FileName { get; set; } = string.Empty;

    public string ContentType { get; set; } = string.Empty;

    public long SizeBytes { get; set; }
}

// A file on its way to the server. The caller disposes the stream.
public sealed class HomeworkUpload
{
    public string FileName { get; set; } = string.Empty;

    public Stream Content { get; set; } = Stream.Null;
}

public sealed class SubmitHomeworkRequest
{
    // The answer may be empty when at least one file is attached.
    [StringLength(8000, ErrorMessage = "Your answer cannot exceed 8000 characters.")]
    public string ResponseText { get; set; } = string.Empty;

    // Files from an earlier submission to keep. Every other earlier file
    // is removed.
    public List<int> KeepFileIds { get; set; } = [];
}

// ---- Quizzes ----

public sealed class StudentQuizView
{
    public int Id { get; set; }

    public int GroupId { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public DateTime AvailableFromUtc { get; set; }

    public DateTime AvailableUntilUtc { get; set; }

    // 0 means no time limit besides the closing time.
    public int DurationMinutes { get; set; }

    // Null means unlimited.
    public int? MaxAttempts { get; set; }

    public decimal PassingPercent { get; set; }

    public int QuestionCount { get; set; }

    public decimal TotalPoints { get; set; }

    public bool CanStart { get; set; }

    public string? CannotStartReason { get; set; }

    // Set when the student left an attempt unfinished: they can resume it.
    public int? InProgressAttemptId { get; set; }

    public List<StudentAttemptSummary> Attempts { get; set; } = [];

    // Times the student has left this quiz while taking it.
    public int Leaves { get; set; }

    // The student is recorded on camera while taking it.
    public bool CameraRequired { get; set; }
}

public sealed class StudentAttemptSummary
{
    public int AttemptId { get; set; }

    public int QuizId { get; set; }

    public int AttemptNumber { get; set; }

    public AttemptStatus Status { get; set; }

    public DateTime StartedAtUtc { get; set; }

    public DateTime? SubmittedAtUtc { get; set; }

    public decimal MaxScore { get; set; }

    // Score and result show only after the teacher publishes the grade.
    public bool ResultPublished { get; set; }

    public decimal? Score { get; set; }

    public bool? Passed { get; set; }

    // Flagged for leaving the quiz more than once.
    public bool Flagged { get; set; }
}

// An attempt being taken. Questions carry no correct answers.
public sealed class StudentAttemptView
{
    public int AttemptId { get; set; }

    public int QuizId { get; set; }

    public int GroupId { get; set; }

    public string QuizTitle { get; set; } = string.Empty;

    public int AttemptNumber { get; set; }

    public AttemptStatus Status { get; set; }

    public DateTime StartedAtUtc { get; set; }

    // When time runs out, by the server's clock.
    public DateTime DeadlineUtc { get; set; }

    // The server's clock now, so the page can correct for a wrong
    // clock on the student's device.
    public DateTime ServerNowUtc { get; set; }

    // Empty once the attempt is submitted.
    public List<StudentQuestion> Questions { get; set; } = [];

    // Times the student has left this quiz, and whether this attempt is
    // flagged for it.
    public int Leaves { get; set; }

    public bool Flagged { get; set; }

    // A confirmed parent is linked, so a flag is sent to them too.
    public bool ParentLinked { get; set; }

    // Questions show only while the camera records.
    public bool CameraRequired { get; set; }
}

public sealed class StudentQuestion
{
    public int Id { get; set; }

    public QuestionType Type { get; set; }

    public string Text { get; set; } = string.Empty;

    public decimal Points { get; set; }

    // Choices, the left side of matching pairs, or the items to put in
    // order (already shuffled). Empty for fill-in and written questions.
    public List<StudentQuestionOption> Options { get; set; } = [];

    // Matching only: the right-hand texts to pick from, in A-Z order.
    public List<string> MatchChoices { get; set; } = [];

    // What the student saved so far.
    public QuizAnswerData? Answer { get; set; }
}

public sealed class StudentQuestionOption
{
    public int Id { get; set; }

    public string Text { get; set; } = string.Empty;
}

public sealed class SaveAttemptAnswersRequest
{
    public List<StudentAnswerInput> Answers { get; set; } = [];
}

public sealed class StudentAnswerInput
{
    public int QuestionId { get; set; }

    public QuizAnswerData Data { get; set; } = new();
}
