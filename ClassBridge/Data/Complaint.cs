using System.ComponentModel.DataAnnotations;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Models;

public class Complaint
{
    public int Id { get; set; }

    public int WorkspaceId { get; set; }

    [MaxLength(450)]
    public string SubmittedByUserId { get; set; } = string.Empty;

    // The teacher for complaints from students and parents,
    // or the parent for complaints written by the teacher.
    [MaxLength(450)]
    public string RecipientUserId { get; set; } = string.Empty;

    // Optional: the student the complaint is about (teacher complaints).
    [MaxLength(450)]
    public string? AboutStudentUserId { get; set; }

    [MaxLength(ComplaintLimits.MaxSubjectLength)]
    public string Subject { get; set; } = string.Empty;

    [MaxLength(ComplaintLimits.MaxDescriptionLength)]
    public string Description { get; set; } = string.Empty;

    public ComplaintStatus Status { get; set; } = ComplaintStatus.Open;

    [MaxLength(ComplaintLimits.MaxResolutionLength)]
    public string? ResolutionNote { get; set; }

    [MaxLength(450)]
    public string? ResolvedByUserId { get; set; }

    public DateTime? ResolvedAtUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? UpdatedAtUtc { get; set; }
}