namespace ClassBridge.Client.Contracts;

// One question the student lost points on, from a published quiz or a marked
// interactive exercise. The correct answer is never included.
public sealed class StudentMistake
{
    public string Kind { get; set; } = "Quiz"; // Quiz | Exercise

    public string Source { get; set; } = string.Empty;

    public int GroupId { get; set; }

    public string GroupName { get; set; } = string.Empty;

    public int? LessonId { get; set; }

    public string LessonTitle { get; set; } = string.Empty;

    public string Question { get; set; } = string.Empty;

    public decimal Points { get; set; }

    public decimal MaxPoints { get; set; }

    public string? Feedback { get; set; }

    public DateTime DateUtc { get; set; }

    public string Url { get; set; } = string.Empty;
}

public sealed class StudentMistakesResponse
{
    public List<StudentMistake> Mistakes { get; set; } = [];

    // Sticky note: topics to focus on per lesson, and one short motivating line.
    public string? Note { get; set; }

    public string? Motivation { get; set; }
}
