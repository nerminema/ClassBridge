using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Client.Contracts;

// Mirrors ClassBridge.Data.ParentLinks (stored on the student's account).
public static class ParentLinkStatus
{
    public const int None = 0;
    public const int Pending = 1;
    public const int Confirmed = 2;
    public const int Declined = 3;

    public static string Label(int status) => status switch
    {
        Pending => "Waiting for approval",
        Confirmed => "Approved",
        Declined => "Revoked",
        _ => "Not linked"
    };
}

public sealed class ParentChildSummary
{
    public int StudentId { get; set; }
    public string StudentCode { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public int LinkStatus { get; set; }
}

public class ParentListItem
{
    public string UserId { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? PhoneNumber { get; set; }

    // False until the parent has chosen a password from the invitation email.
    public bool IsActivated { get; set; }

    public List<ParentChildSummary> Children { get; set; } = [];
}

public sealed class ParentDetailsResponse : ParentListItem
{
    public DateTime CreatedAtUtc { get; set; }

    // The email can only be corrected before the parent activates the account.
    public bool CanChangeEmail { get; set; }
}

public sealed class ParentListResponse
{
    public List<ParentListItem> Items { get; set; } = [];
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
}

public class SaveParentRequest
{
    [Required(ErrorMessage = "Enter the parent's full name.")]
    [StringLength(150, MinimumLength = 2)]
    [Display(Name = "Full name")]
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter the parent's email address.")]
    [EmailAddress(ErrorMessage = "Enter a valid email address.")]
    [StringLength(256)]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter the parent's phone number.")]
    [Phone(ErrorMessage = "Enter a valid phone number.")]
    [StringLength(30)]
    [Display(Name = "Phone number")]
    public string PhoneNumber { get; set; } = string.Empty;
}

public sealed class CreateParentRequest : SaveParentRequest
{
    // Optional: a student profile (with a login) to link straight away.
    public int? StudentId { get; set; }
}

public sealed class CreateParentResponse
{
    public ParentDetailsResponse Parent { get; set; } = new();
    public bool InvitationSent { get; set; }
}

public sealed class ResendInvitationResponse
{
    public bool InvitationSent { get; set; }
}

public sealed class ParentLinkItem
{
    public int StudentId { get; set; }
    public string StudentCode { get; set; } = string.Empty;
    public string StudentName { get; set; } = string.Empty;

    // The parent phone number the student entered on their profile.
    public string? ParentPhoneOnProfile { get; set; }

    public int Status { get; set; }
    public string? ParentUserId { get; set; }
    public string? ParentName { get; set; }
    public string? ParentEmail { get; set; }
    public string? ParentPhoneNumber { get; set; }
}

public sealed class ParentLinkListResponse
{
    public List<ParentLinkItem> Items { get; set; } = [];
    public int PendingCount { get; set; }
    public int ApprovedCount { get; set; }
    public int UnlinkedCount { get; set; }
}

public sealed class ParentOption
{
    public string UserId { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string? Email { get; set; }
}

public sealed class StudentAccountOption
{
    public int StudentId { get; set; }
    public string StudentCode { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public bool HasApprovedParent { get; set; }
}

public sealed class ParentLinkOptionsResponse
{
    public List<ParentOption> Parents { get; set; } = [];
    public List<StudentAccountOption> Students { get; set; } = [];
}

public sealed class CreateParentLinkRequest
{
    [Range(1, int.MaxValue, ErrorMessage = "Choose a student.")]
    public int StudentId { get; set; }

    [Required(ErrorMessage = "Choose a parent.")]
    public string ParentUserId { get; set; } = string.Empty;
}

public sealed class ParentOperationException(int statusCode, string message)
    : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}
