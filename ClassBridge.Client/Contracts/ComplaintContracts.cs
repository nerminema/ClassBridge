using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Client.Contracts;

public enum ComplaintStatus
{
    Open = 0,
    InReview = 1,
    Resolved = 2,
    Rejected = 3
}

public static class ComplaintLimits
{
    public const int MaxSubjectLength = 150;
    public const int MaxDescriptionLength = 2000;
    public const int MaxResolutionLength = 1000;
}

// One row in the complaints list (SCR-70).
public class ComplaintItem
{
    public int Id { get; set; }

    public string Subject { get; set; } = string.Empty;

    public ComplaintStatus Status { get; set; }

    public string SubmittedByName { get; set; } = string.Empty;

    // Teacher, Student or Parent.
    public string SubmittedByRole { get; set; } = string.Empty;

    public string RecipientName { get; set; } = string.Empty;

    public string? AboutStudentName { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public bool IsMine { get; set; }
}

public class ComplaintListResponse
{
    public List<ComplaintItem> Items { get; set; } = [];

    public int TotalCount { get; set; }

    public int Page { get; set; }

    public int PageSize { get; set; }

    // Complaints still waiting for a final answer (Open or InReview).
    public int PendingCount { get; set; }
}

// Details and resolution screen (SCR-72).
public class ComplaintDetails
{
    public int Id { get; set; }

    public string Subject { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public ComplaintStatus Status { get; set; }

    public string SubmittedByName { get; set; } = string.Empty;

    public string SubmittedByRole { get; set; } = string.Empty;

    public string RecipientName { get; set; } = string.Empty;

    public string? AboutStudentName { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public string? ResolutionNote { get; set; }

    public string? ResolvedByName { get; set; }

    public DateTime? ResolvedAtUtc { get; set; }

    // True only for the teacher, who manages the status.
    public bool CanManage { get; set; }
}

// Submit Complaint (SCR-71). Students and parents send only subject and
// description. Teachers also choose the parent and, optionally, the student.
public class SubmitComplaintRequest
{
    [Required(ErrorMessage = "Subject is required.")]
    [StringLength(ComplaintLimits.MaxSubjectLength)]
    public string Subject { get; set; } = string.Empty;

    [Required(ErrorMessage = "Description is required.")]
    [StringLength(ComplaintLimits.MaxDescriptionLength)]
    public string Description { get; set; } = string.Empty;

    public string? RecipientUserId { get; set; }

    public string? AboutStudentUserId { get; set; }
}

public class UpdateComplaintStatusRequest
{
    public ComplaintStatus Status { get; set; }

    [StringLength(ComplaintLimits.MaxResolutionLength)]
    public string? ResolutionNote { get; set; }
}