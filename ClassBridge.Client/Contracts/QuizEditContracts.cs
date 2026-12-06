using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Client.Contracts;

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

    public DateTime AvailableFromUtc { get; set; } =
        DateTime.UtcNow.Date.AddDays(1);

    public DateTime AvailableUntilUtc { get; set; } =
        DateTime.UtcNow.Date.AddDays(8);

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

    public IEnumerable<ValidationResult> Validate(
        ValidationContext validationContext)
    {
        if (AvailableUntilUtc <= AvailableFromUtc)
        {
            yield return new ValidationResult(
                "The end time must be after the start time.",
                new[] { nameof(AvailableUntilUtc) });
        }
    }
}