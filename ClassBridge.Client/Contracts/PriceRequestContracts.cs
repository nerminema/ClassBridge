using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Client.Contracts;

// An organization asking a teacher to change what one of their groups costs.
// Only the fee: the payment plan and renewal day stay with the teacher.
public sealed record PriceRequestItem(
    int Id,
    int GroupId,
    string GroupName,
    string OrganizationName,
    string TeacherName,
    string RequestedByName,
    BillingInterval BillingInterval,
    decimal OldFeeEgp,
    decimal RequestedFeeEgp,
    string? Note,
    PriceRequestStatus Status,
    DateTime CreatedAtUtc,
    DateTime? AnsweredAtUtc,
    string? AnswerNote);

public sealed class NewPriceRequest
{
    public decimal? FeeEgp { get; set; }

    [StringLength(500, ErrorMessage = "The note cannot exceed 500 characters.")]
    public string? Note { get; set; }
}
