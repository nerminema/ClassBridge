using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Client.Contracts;

// ------------------------------------------------------------ subjects

public sealed class SubjectItem
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Code { get; set; }
    public bool IsArchived { get; set; }

    // Groups (open or archived) tagged with this subject.
    public int GroupCount { get; set; }
}

public sealed class SaveSubjectRequest
{
    [Required(ErrorMessage = "Subject name is required.")]
    [StringLength(100, ErrorMessage = "Subject name cannot exceed 100 characters.")]
    public string Name { get; set; } = string.Empty;

    [StringLength(20, ErrorMessage = "The code cannot exceed 20 characters.")]
    public string? Code { get; set; }
}

// --------------------------------------------------------------- terms

public sealed class TermItem
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateOnly StartsOn { get; set; }
    public DateOnly EndsOn { get; set; }
    public bool IsArchived { get; set; }
    public int GroupCount { get; set; }

    // Today (Cairo time) falls inside the term.
    public bool IsCurrent { get; set; }
}

public sealed class SaveTermRequest : IValidatableObject
{
    [Required(ErrorMessage = "Term name is required.")]
    [StringLength(100, ErrorMessage = "Term name cannot exceed 100 characters.")]
    public string Name { get; set; } = string.Empty;

    [Required(ErrorMessage = "Choose the first day of the term.")]
    public DateOnly? StartsOn { get; set; }

    [Required(ErrorMessage = "Choose the last day of the term.")]
    public DateOnly? EndsOn { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (StartsOn is { } start && EndsOn is { } end)
        {
            if (end < start)
            {
                yield return new ValidationResult(
                    "The term must end on or after the day it starts.",
                    [nameof(EndsOn)]);
            }
            else if (end.DayNumber - start.DayNumber > 3 * 366)
            {
                yield return new ValidationResult(
                    "A term cannot be longer than three years.",
                    [nameof(EndsOn)]);
            }
        }
    }
}

// --------------------------------------------------------------- staff

// An assistant and the groups of this workspace they are active in.
public sealed class StaffMemberItem
{
    public string UserId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Email { get; set; }
    public List<StaffGroupItem> Groups { get; set; } = [];
}

public sealed class StaffGroupItem
{
    public int GroupId { get; set; }
    public string GroupName { get; set; } = string.Empty;
    public bool IsArchived { get; set; }
    public DateTime JoinedAtUtc { get; set; }
}

public sealed class AssignStaffRequest
{
    // An assistant already on the list...
    public string? UserId { get; set; }

    // ...or the email of an account with the Assistant role.
    [EmailFormat]
    [StringLength(EmailFormatAttribute.MaxLength)]
    public string? Email { get; set; }

    [Range(1, int.MaxValue, ErrorMessage = "Choose a group.")]
    public int GroupId { get; set; }
}

// What the create-group and group-settings forms offer.
public sealed class GroupFormOptions
{
    public List<SubjectItem> Subjects { get; set; } = [];
    public List<TermItem> Terms { get; set; } = [];
    public List<StaffMemberItem> Assistants { get; set; } = [];

    // An organization's teacher picks from the organization's assistants
    // and doesn't add accounts.
    public bool FromOrganization { get; set; }
}

// --------------------------------------------------------------- audit

public sealed class WorkspaceAuditItem
{
    public long Id { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public string ActorName { get; set; } = string.Empty;
    public string? ActorEmail { get; set; }
    public string Action { get; set; } = string.Empty;
    public string TargetType { get; set; } = string.Empty;
    public string? TargetId { get; set; }
    public string? TargetName { get; set; }
    public string? Details { get; set; }
}

public sealed class WorkspaceAuditListResponse
{
    public List<WorkspaceAuditItem> Items { get; set; } = [];
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }

    // The target types that appear in the log, for the filter.
    public List<string> TargetTypes { get; set; } = [];
}

// ------------------------------------------------------------- archive

public static class ArchivedRecordType
{
    public const string Student = "Student";
    public const string Group = "Group";
    public const string Lesson = "Lesson";
    public const string Assignment = "Homework";
    public const string Quiz = "Quiz";
    public const string Announcement = "Announcement";
    public const string Subject = "Subject";
    public const string Term = "Term";

    public static readonly string[] All =
        [Student, Group, Lesson, Assignment, Quiz, Announcement, Subject, Term];
}

public sealed class ArchivedRecordItem
{
    public string Type { get; set; } = string.Empty;
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;

    // A second line: student code, group name, term dates...
    public string? Detail { get; set; }

    // Last change, which for most records is when it was archived.
    public DateTime? ChangedAtUtc { get; set; }

    // Where the record opens, when it has its own page.
    public string? Link { get; set; }
}

public sealed class ArchivedRecordsResponse
{
    public List<ArchivedRecordItem> Items { get; set; } = [];
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }

    // Archived records per type (before the search and type filters).
    public Dictionary<string, int> Counts { get; set; } = [];
}

// ---------------------------------------------------- student history

public sealed class StudentHistoryResponse
{
    public List<StudentEnrollmentItem> Enrollments { get; set; } = [];
    public List<StudentHistoryGrade> Grades { get; set; } = [];
    public List<StudentPaymentItem> Payments { get; set; } = [];

    // Averages over graded work, in percent; null when nothing is graded.
    public decimal? HomeworkAveragePercent { get; set; }
    public decimal? QuizAveragePercent { get; set; }
}

public sealed class StudentEnrollmentItem
{
    public int GroupId { get; set; }
    public string GroupName { get; set; } = string.Empty;
    public string? SubjectName { get; set; }
    public string? TermName { get; set; }
    public bool GroupArchived { get; set; }
    public GroupMemberStatus Status { get; set; }
    public DateTime JoinedAtUtc { get; set; }
    public DateTime? LeftAtUtc { get; set; }
    public DateTime? PaidUntilUtc { get; set; }
}

public sealed class StudentHistoryGrade
{
    public string Type { get; set; } = string.Empty; // "Homework" or "Quiz"
    public int ItemId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string GroupName { get; set; } = string.Empty;
    public DateTime DateUtc { get; set; }

    // Null while it waits to be marked.
    public decimal? Score { get; set; }
    public decimal MaxScore { get; set; }
    public decimal? Percent { get; set; }
    public bool IsPublished { get; set; }
    public bool WasLate { get; set; }
    public bool? Passed { get; set; }
}

public sealed class StudentPaymentItem
{
    public DateTime DateUtc { get; set; }
    public string GroupName { get; set; } = string.Empty;

    // "Join", "Renewal" or "Lesson: <title>".
    public string Kind { get; set; } = string.Empty;
    public decimal AmountEgp { get; set; }

    // "Paid", "Pending" or "Failed".
    public string Status { get; set; } = string.Empty;
}

// Expected errors from the workspace screens, with an HTTP status.
public sealed class WorkspaceOperationException(int statusCode, string message)
    : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}
