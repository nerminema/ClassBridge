using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;

namespace ClassBridge.Client.Components.Students;

// Labels, badge tones and links shared by My homework, My quizzes and
// Grades, so the three pages describe work the same way.
public static class StudentWorkText
{
    public static string Label(string status) => status switch
    {
        StudentWorkStatus.ToDo => "To do",
        StudentWorkStatus.DueSoon => "Due soon",
        StudentWorkStatus.Overdue => "Overdue · late work accepted",
        StudentWorkStatus.Missed => "Missed",
        StudentWorkStatus.Submitted => "Waiting for grade",
        StudentWorkStatus.Graded => "Graded",
        StudentWorkStatus.Upcoming => "Upcoming",
        StudentWorkStatus.Open => "Open now",
        StudentWorkStatus.InProgress => "In progress",
        _ => status
    };

    public static string QuizLabel(string status) =>
        status == StudentWorkStatus.Submitted ? "Waiting for results" : Label(status);

    public static string Tone(string status) => status switch
    {
        StudentWorkStatus.Graded => "success",
        StudentWorkStatus.Submitted => "info",
        StudentWorkStatus.DueSoon or StudentWorkStatus.Overdue or StudentWorkStatus.InProgress => "warning",
        StudentWorkStatus.Missed => "danger",
        StudentWorkStatus.Open => "info",
        _ => "neutral"
    };

    // Locked work opens the group's payment prompt instead.
    public static string LockedLink(int groupId) =>
        groupId > 0 ? $"/groups/{groupId}/classroom" : "/student/groups";

    public static string Date(DateTime utc) =>
        WorkspaceTime.ToLocal(utc).ToString("ddd d MMM, HH:mm");

    public static string Relative(DateTime utc, DateTime nowUtc)
    {
        var span = utc - nowUtc;
        var past = span < TimeSpan.Zero;
        var abs = past ? -span : span;

        string text =
            abs.TotalMinutes < 60 ? $"{Math.Max(1, (int)abs.TotalMinutes)} min" :
            abs.TotalHours < 24 ? $"{(int)abs.TotalHours} h" :
            $"{(int)abs.TotalDays} day{((int)abs.TotalDays == 1 ? "" : "s")}";

        return past ? $"{text} ago" : $"in {text}";
    }

    public static string Percent(decimal? value) =>
        value is { } v ? $"{v:0.#}%" : "—";

    // Kept left-to-right: in Arabic "9 / 10" would otherwise read "10 / 9".
    public static string Score(decimal score, decimal max) =>
        $"\u2066{score:0.##} / {max:0.##}\u2069";
}
