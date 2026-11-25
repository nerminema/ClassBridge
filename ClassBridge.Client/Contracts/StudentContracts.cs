using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Client.Contracts;

public sealed class CreateStudentRequest
{
    [Required]
    [StringLength(30)]
    [Display(Name = "Student code")]
    public string StudentCode { get; set; } = string.Empty;

    [Required]
    [StringLength(150, MinimumLength = 2)]
    [Display(Name = "Full name")]
    public string FullName { get; set; } = string.Empty;

    [EmailAddress]
    [StringLength(256)]
    public string? Email { get; set; }

    [StringLength(30)]
    [Display(Name = "Phone number")]
    public string? PhoneNumber { get; set; }

    [Display(Name = "Date of birth")]
    public DateOnly? DateOfBirth { get; set; }
}

public sealed class StudentListItem
{
    public int Id { get; set; }

    public string StudentCode { get; set; } = string.Empty;

    public string FullName { get; set; } = string.Empty;

    public string? Email { get; set; }

    public string? PhoneNumber { get; set; }

    public DateOnly? DateOfBirth { get; set; }
}

public sealed class StudentListResponse
{
    public List<StudentListItem> Items { get; set; } = [];

    public int TotalCount { get; set; }

    public int Page { get; set; }

    public int PageSize { get; set; }
}