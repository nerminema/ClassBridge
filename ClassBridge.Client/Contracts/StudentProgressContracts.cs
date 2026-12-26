namespace ClassBridge.Client.Contracts;

// Everything a student has to do and has done, across all their groups.
// Grades only appear once the teacher publishes them (quizzes also once
// they close), the same rule as the homework and quiz pages.
public sealed class StudentProgressResponse
{
    public List<StudentProgressGroup> Groups { get; set; } = [];
    public List<StudentHomeworkListItem> Homework { get; set; } = [];
    public List<StudentQuizListItem> Quizzes { get; set; } = [];

    // The interactive ebooks of the student's groups, shown as exercises.
    public List<StudentExerciseItem> Exercises { get; set; } = [];
    public DateTime ServerNowUtc { get; set; }

    // Attendance, quizzes, homework and exercises in one figure.
    public PerformanceSummary Performance { get; set; } = new();
}

public static class StudentExerciseStatus
{
    public const string NotStarted = "NotStarted";
    public const string InProgress = "InProgress";
    public const string Done = "Done";
}

// One interactive ebook. Done means at least one try was submitted.
public sealed class StudentExerciseItem
{
    public int EbookId { get; set; }
    public int GroupId { get; set; }
    public string GroupName { get; set; } = string.Empty;
    public bool IsLocked { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Status { get; set; } = StudentExerciseStatus.NotStarted;
    public int TriesDone { get; set; }
    public DateTime? DoneAtUtc { get; set; }

    // The best try. Left empty when the progress is shown to a parent, who
    // sees which exercises were done and not the marks.
    public decimal? Score { get; set; }
    public decimal? MaxScore { get; set; }
}

public static class StudentWorkStatus
{
    // Homework
    public const string ToDo = "ToDo";
    public const string DueSoon = "DueSoon";
    public const string Overdue = "Overdue";        // late work still accepted
    public const string Missed = "Missed";          // past due, nothing handed in
    public const string Submitted = "Submitted";    // waiting for the grade
    public const string Graded = "Graded";

    // Quizzes (plus Missed, Submitted and Graded above)
    public const string Upcoming = "Upcoming";
    public const string Open = "Open";
    public const string InProgress = "InProgress";

    // Homework due within this many days counts as "due soon".
    public const int DueSoonDays = 2;
}

public sealed class StudentProgressGroup
{
    // 0 for work given to every student of a teacher's workspace.
    public int GroupId { get; set; }
    public string GroupName { get; set; } = string.Empty;

    // The subscription ended (or the group is suspended): items link to
    // the payment prompt instead of the work.
    public bool IsLocked { get; set; }

    public int HomeworkAssigned { get; set; }
    public int HomeworkSubmitted { get; set; }
    public int HomeworkMissed { get; set; }
    public int HomeworkOpen { get; set; }

    public int QuizzesAssigned { get; set; }
    public int QuizzesTaken { get; set; }
    public int QuizzesMissed { get; set; }
    public int QuizzesOpen { get; set; }

    // Averages of the published grades, in percent; null when none yet.
    public decimal? HomeworkAveragePercent { get; set; }
    public decimal? QuizAveragePercent { get; set; }
    public decimal? OverallPercent { get; set; }

    public List<StudentGradeItem> Grades { get; set; } = [];
}

public sealed class StudentGradeItem
{
    public string Type { get; set; } = string.Empty; // "Homework" or "Quiz"
    public int ItemId { get; set; }
    public string Title { get; set; } = string.Empty;
    public DateTime DateUtc { get; set; }
    public decimal Score { get; set; }
    public decimal MaxScore { get; set; }
    public decimal Percent { get; set; }
    public bool? Passed { get; set; }
    public bool WasLate { get; set; }
    public string? Feedback { get; set; }
}

public sealed class StudentHomeworkListItem
{
    public int Id { get; set; }
    public int GroupId { get; set; }
    public string GroupName { get; set; } = string.Empty;
    public bool IsLocked { get; set; }
    public string Title { get; set; } = string.Empty;
    public DateTime DueAtUtc { get; set; }
    public decimal MaxScore { get; set; }
    public bool AllowLateSubmissions { get; set; }
    public int LatePenaltyPercent { get; set; }
    public string Status { get; set; } = StudentWorkStatus.ToDo;
    public DateTime? SubmittedAtUtc { get; set; }
    public bool WasLate { get; set; }
    public decimal? Score { get; set; }
}

public sealed class StudentQuizListItem
{
    public int Id { get; set; }
    public int GroupId { get; set; }
    public string GroupName { get; set; } = string.Empty;
    public bool IsLocked { get; set; }
    public string Title { get; set; } = string.Empty;
    public DateTime AvailableFromUtc { get; set; }
    public DateTime AvailableUntilUtc { get; set; }
    public int DurationMinutes { get; set; }
    public int? MaxAttempts { get; set; }
    public int AttemptsUsed { get; set; }
    public bool CanRetake { get; set; }
    public decimal PassingPercent { get; set; }
    public string Status { get; set; } = StudentWorkStatus.Upcoming;
    public int? InProgressAttemptId { get; set; }

    // The best published result.
    public decimal? Score { get; set; }
    public decimal? MaxScore { get; set; }
    public decimal? Percent { get; set; }
    public bool? Passed { get; set; }

    // An attempt at this quiz is flagged for leaving it.
    public bool Flagged { get; set; }
}
