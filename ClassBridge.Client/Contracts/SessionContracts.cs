using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Client.Contracts;

public sealed class SessionItem
{
    public int Id { get; set; }

    // Null only for sessions created before groups existed.
    public int? GroupId { get; set; }

    public string? GroupName { get; set; }

    public string Title { get; set; } = string.Empty;

    public DateTime StartsAtUtc { get; set; }

    public DateTime EndsAtUtc { get; set; }

    public string? Location { get; set; }

    public string? Notes { get; set; }

    public bool IsCancelled { get; set; }

    public string? CancellationReason { get; set; }
}

public sealed class SaveSessionRequest : IValidatableObject
{
    [Range(1, int.MaxValue, ErrorMessage = "Select a group.")]
    [Display(Name = "Group")]
    public int GroupId { get; set; }

    [Required]
    [StringLength(150, MinimumLength = 2)]
    public string Title { get; set; } = string.Empty;

    [Display(Name = "Starts at")]
    public DateTime StartsAtUtc { get; set; }

    [Display(Name = "Ends at")]
    public DateTime EndsAtUtc { get; set; }

    [StringLength(200)]
    public string? Location { get; set; }

    [StringLength(1000)]
    public string? Notes { get; set; }

    public IEnumerable<ValidationResult> Validate(
        ValidationContext validationContext)
    {
        if (EndsAtUtc <= StartsAtUtc)
        {
            yield return new ValidationResult(
                "End time must be after the start time.",
                [nameof(EndsAtUtc)]);
        }
    }
}

public sealed class CancelSessionRequest
{
    [Required]
    [StringLength(500, MinimumLength = 3)]
    public string Reason { get; set; } = string.Empty;
}