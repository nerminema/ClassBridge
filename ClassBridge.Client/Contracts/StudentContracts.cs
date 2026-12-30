using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Client.Contracts;

public class CreateStudentRequest
{
    [Required(ErrorMessage = "Enter a student code."), StringLength(30, ErrorMessage = "The student code can be at most 30 characters."), Display(Name = "Student code")]
    public string StudentCode { get; set; } = string.Empty;

    [Required(ErrorMessage = "Enter the student's full name."), StringLength(150, MinimumLength = 2, ErrorMessage = "The full name must be 2 to 150 characters."), Display(Name = "Full name")]
    public string FullName { get; set; } = string.Empty;

    [EmailFormat, StringLength(EmailFormatAttribute.MaxLength)]
    public string? Email { get; set; }

    [StringLength(30), PhoneNumber, Display(Name = "Phone number")]
    public string? PhoneNumber { get; set; }

    [Display(Name = "Date of birth")]
    public DateOnly? DateOfBirth { get; set; }
}

// The student code is the only thing a teacher can change afterwards. Name,
// email, phone and date of birth are the student's own personal details.
public sealed class UpdateStudentRequest
{
    [Required(ErrorMessage = "Enter a student code."), StringLength(30, ErrorMessage = "The student code can be at most 30 characters."), Display(Name = "Student code")]
    public string StudentCode { get; set; } = string.Empty;

    // Null is the valid version of a student that has never been updated.
    public DateTime? ExpectedUpdatedAtUtc { get; set; }
}

public sealed class ChangeStudentStatusRequest
{
    public DateTime? ExpectedUpdatedAtUtc { get; set; }
}

public class StudentListItem
{
    public int Id { get; set; }
    public string StudentCode { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? PhoneNumber { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    public bool IsArchived { get; set; }

    // A warning needs somebody to receive it.
    public bool HasLoginAccount { get; set; }

    // The login account, so the teacher can message the student.
    public string? UserId { get; set; }

    // Flagged for leaving a quiz; the teacher removes it from the profile.
    public bool Flagged { get; set; }
}

public sealed class StudentDetailsResponse : StudentListItem
{
    public string? ParentPhone { get; set; }

    public DateTime CreatedAtUtc { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }

    // The attempts behind the flag.
    public List<StudentFlagItem> Flags { get; set; } = [];
}

public sealed class StudentListResponse
{
    public List<StudentListItem> Items { get; set; } = [];
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
}

// Shared by the server and WebAssembly gateway so both render modes show
// the same expected validation, access, not-found and conflict messages.
public sealed class StudentOperationException(int statusCode, string message)
    : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}
