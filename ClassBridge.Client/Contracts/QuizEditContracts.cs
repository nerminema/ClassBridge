using System.ComponentModel.DataAnnotations;
using ClassBridge.Client.Services;

namespace ClassBridge.Client.Contracts;

// Who marks written answers and when students see their results.
public enum QuizMarking
{
    // Written answers wait for the teacher; each result is published as soon
    // as the teacher finishes marking it (the rest when the quiz closes).
    Teacher = 0,

    // Everything is marked by the computer and each student sees the
    // result as soon as they submit.
    AutoOnSubmit = 1,

    // Everything is marked by the computer; results are published when
    // the quiz closes.
    AutoAtClose = 2
}

public sealed class QuizDetails
{
    public int Id { get; set; }

    public int? GroupId { get; set; }

    public string? GroupName { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public DateTime AvailableFromUtc { get; set; }

    public DateTime AvailableUntilUtc { get; set; }

    public int DurationMinutes { get; set; }

    public int? MaxAttempts { get; set; }

    public decimal PassingPercent { get; set; }

    public bool IsPublished { get; set; }

    public QuizMarking Marking { get; set; }

    // "Open camera": students are recorded while they take it.
    public bool CameraRequired { get; set; }
}

public sealed class SaveQuizRequest : IValidatableObject
{
    // Leave empty to open the quiz to every student in the workspace.
    public int? GroupId { get; set; }

    [Required(ErrorMessage = "Title is required.")]
    [StringLength(200, ErrorMessage = "Title cannot exceed 200 characters.")]
    public string Title { get; set; } = string.Empty;

    [StringLength(4000, ErrorMessage = "Description cannot exceed 4000 characters.")]
    public string Description { get; set; } = string.Empty;

    // Open from now: a teacher who publishes today expects students to see it today.
    public DateTime AvailableFromUtc { get; set; } = ThisMinute();
    // Midnight in Cairo, so the form shows 00:00 (UTC midnight shows as 02:00).

    public DateTime AvailableUntilUtc { get; set; } = CairoMidnight(daysAhead: 8);

    private static DateTime ThisMinute()
    {
        var now = DateTime.UtcNow;
        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMinute));
    }

    private static DateTime CairoMidnight(int daysAhead) =>
        WorkspaceTime.ToUtc(
            WorkspaceTime.ToLocal(DateTime.UtcNow).Date.AddDays(daysAhead));

    [Range(1, 600,
        ErrorMessage = "Duration must be between 1 and 600 minutes.")]
    public int DurationMinutes { get; set; } = 30;

    // Empty means unlimited attempts.
    [Range(1, 100,
        ErrorMessage = "Attempts must be between 1 and 100, or empty for unlimited.")]
    public int? MaxAttempts { get; set; }

    [Range(typeof(decimal), "0", "100",
        ErrorMessage = "Passing score must be between 0 and 100.")]
    public decimal PassingPercent { get; set; } = 50;

    public bool IsPublished { get; set; }

    public QuizMarking Marking { get; set; } = QuizMarking.Teacher;

    public bool CameraRequired { get; set; }

    public IEnumerable<ValidationResult> Validate(
        ValidationContext validationContext)
    {
        if (!Enum.IsDefined(Marking))
        {
            yield return new ValidationResult(
                "Choose how the quiz is marked.",
                new[] { nameof(Marking) });
        }

        if (AvailableUntilUtc <= AvailableFromUtc)
        {
            yield return new ValidationResult(
                "The end time must be after the start time.",
                new[] { nameof(AvailableUntilUtc) });
        }
    }
}