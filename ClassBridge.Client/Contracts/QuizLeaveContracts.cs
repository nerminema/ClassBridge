namespace ClassBridge.Client.Contracts;

// A student leaving a running quiz (another tab, app, window or page), as
// seen by cb-exam.js.
public sealed class QuizAwayReport
{
    // When the student left, by their device's clock. It names the departure,
    // so its two reports (still away, then back) count once.
    public long Key { get; set; }

    public int AwayMs { get; set; }

    // True when the student is back on the page.
    public bool Returned { get; set; }
}

public sealed class QuizAwayState
{
    // Departures from this quiz so far, over all the student's attempts.
    public int Leaves { get; set; }

    // This attempt is flagged.
    public bool Flagged { get; set; }
}

public static class QuizLeaves
{
    // Shorter than this is a slip (a stray click, a popup), not leaving.
    // cb-exam.js waits the same time before it reports.
    public const int MinAwayMs = 2000;

    // The first departure is a warning; the next one flags the attempt.
    public const int FlagAt = 2;

    // The leave record the teacher reads, such as "Left once, 12 s away".
    public static string Text(int leaves, int awaySeconds)
    {
        var away = awaySeconds >= 60
            ? $"{awaySeconds / 60} min {awaySeconds % 60} s"
            : $"{awaySeconds} s";

        return leaves == 1
            ? $"Left once, {away} away"
            : $"Left {leaves} times, {away} away";
    }
}

// A flagged attempt, listed on the student's profile while the flag stands.
public sealed class StudentFlagItem
{
    public int AttemptId { get; set; }

    public string QuizTitle { get; set; } = string.Empty;

    public DateTime FlaggedAtUtc { get; set; }

    public int LeaveCount { get; set; }

    public int AwaySeconds { get; set; }
}
