namespace ClassBridge.Client.Contracts;

// The camera recording of one attempt at an open camera quiz, as the
// teacher or assistant watches it.
public sealed class QuizRecordingView
{
    public int AttemptId { get; set; }

    public int QuizId { get; set; }

    public string QuizTitle { get; set; } = string.Empty;

    public string StudentName { get; set; } = string.Empty;

    public string StudentCode { get; set; } = string.Empty;

    public int AttemptNumber { get; set; }

    public DateTime StartedAtUtc { get; set; }

    // Null while the student is still taking the quiz.
    public DateTime? SubmittedAtUtc { get; set; }

    // How long the attempt ran (so far), to compare with what was recorded.
    public int AttemptSeconds { get; set; }

    // The recorder starts again after a reload or a camera that stopped.
    public List<QuizRecordingPart> Parts { get; set; } = [];
}

public sealed class QuizRecordingPart
{
    public int Id { get; set; }

    public DateTime StartedAtUtc { get; set; }

    public int Seconds { get; set; }
}

public static class QuizRecordingText
{
    // Seconds as "5:07" or "1:02:03".
    public static string Clock(int seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, seconds));

        return time.TotalHours >= 1
            ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}"
            : $"{(int)time.TotalMinutes}:{time.Seconds:00}";
    }

    // What to tell the student when cb-camera.js cannot use the camera.
    public static string CameraProblem(string code) => code switch
    {
        "denied" => "The camera is blocked. Allow the camera for this site in your browser, then try again.",
        "none" => "No camera was found. Use a phone or computer with a camera.",
        "unsupported" => "This browser cannot record the camera. Use an up-to-date Chrome, Edge, Firefox or Safari.",
        _ => "The camera could not be opened. Close other apps that use it, then try again."
    };
}
