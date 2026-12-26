using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Client.Contracts;

// Announcements an organization sends to everyone, to one teacher's people or
// to one group.
public sealed record OrganizationNotice(
    int Id,
    string Title,
    string Body,
    string OrganizationName,
    // Both empty for the whole organization; a group's teacher is named too.
    string? TeacherName,
    string? GroupName,
    // Students and their parents as well as staff.
    bool IncludeFamilies,
    string CreatedByName,
    DateTime PublishedAtUtc,
    DateTime? ArchivedAtUtc);

public sealed record NoticeTargetGroup(int Id, string Name);

public sealed record NoticeTargetTeacher(string UserId, string Name, List<NoticeTargetGroup> Groups);

public sealed record OrganizationNoticeBoard(
    string OrganizationName,
    List<NoticeTargetTeacher> Teachers,
    List<OrganizationNotice> Notices);

public sealed class NewOrganizationNotice
{
    [Required(ErrorMessage = "Add a title.")]
    [StringLength(150, ErrorMessage = "The title cannot exceed 150 characters.")]
    public string Title { get; set; } = "";

    [Required(ErrorMessage = "Write the announcement.")]
    [StringLength(4000, ErrorMessage = "The announcement cannot exceed 4000 characters.")]
    public string Body { get; set; } = "";

    // Empty for the whole organization.
    public string? TeacherUserId { get; set; }

    // One of that teacher's groups, or empty for all their people.
    public int? GroupId { get; set; }

    public bool IncludeFamilies { get; set; }
}
