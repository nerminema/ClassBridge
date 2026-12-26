using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Client.Contracts;

// The organization's Groups screen.

public sealed record OrganizationCatalogOption(int Id, string Name, bool IsArchived);

public sealed record OrganizationTeacherOption(
    string UserId,
    string Name,
    bool IsActive,
    List<OrganizationCatalogOption> Subjects,
    List<OrganizationCatalogOption> Terms);

public sealed record OrganizationGroupItem(
    int Id,
    string Name,
    string? Description,
    string TeacherUserId,
    string TeacherName,
    int? SubjectId,
    string? SubjectName,
    int? TermId,
    string? TermName,
    BillingInterval BillingInterval,
    decimal FeeEgp,
    int Students,
    int PaidUp,
    List<string> Assistants,
    bool IsArchived,
    bool IsSuspended,
    // For owners and group managers, to share with students.
    string? JoinPath);

public sealed record OrganizationGroupsView(
    List<OrganizationTeacherOption> Teachers,
    List<OrganizationGroupItem> Groups,
    // The latest price requests, newest first.
    List<PriceRequestItem> PriceRequests);

// What an organization may change on a group. Prices and billing stay with
// the teacher.
public sealed class OrganizationGroupDetails
{
    [Required(ErrorMessage = "Group name is required.")]
    [StringLength(100, ErrorMessage = "Group name cannot exceed 100 characters.")]
    public string Name { get; set; } = "";

    [StringLength(500, ErrorMessage = "Description cannot exceed 500 characters.")]
    public string? Description { get; set; }

    public int? SubjectId { get; set; }

    public int? TermId { get; set; }
}
