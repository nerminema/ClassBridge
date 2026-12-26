using ClassBridge.Client.Contracts;
using ClassBridge.Data;

namespace ClassBridge.Models;

// A centre that manages several teachers. Each of its teachers keeps a
// workspace of their own, linked by Workspace.OrganizationId, so the usual
// "teacher owns the workspace" checks keep them apart.
public class Organization
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Address { get; set; } = string.Empty;

    // How many places (branches) the organization says it has.
    public int PlacesCount { get; set; } = 1;

    public string Phone { get; set; } = string.Empty;

    public string? SecondPhone { get; set; }

    public string? ThirdPhone { get; set; }

    public string OwnerUserId { get; set; } = string.Empty;

    public ApplicationUser OwnerUser { get; set; } = null!;

    public string TimeZoneId { get; set; } = "Africa/Cairo";

    // A platform admin switches it off; its workspaces go off with it.
    public bool IsActive { get; set; } = true;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public ICollection<OrganizationMember> Members { get; set; } = new List<OrganizationMember>();
}

// One account belongs to at most one organization.
public class OrganizationMember
{
    public int Id { get; set; }

    public int OrganizationId { get; set; }

    public Organization Organization { get; set; } = null!;

    public string UserId { get; set; } = string.Empty;

    public ApplicationUser User { get; set; } = null!;

    public OrganizationMemberKind Kind { get; set; }

    // Managers only; the owner may do everything.
    public bool CanManagePeople { get; set; }

    public bool CanManageGroups { get; set; }

    public bool CanManageMoney { get; set; }

    public bool CanSendAnnouncements { get; set; }

    // Teachers only: whether they see what their groups earned.
    public bool MaySeeEarnings { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

// What the organization says it owes a teacher for a period. A record only:
// no money moves on ClassBridge.
public class Payslip
{
    public int Id { get; set; }

    public int OrganizationId { get; set; }

    public Organization Organization { get; set; } = null!;

    public string TeacherUserId { get; set; } = string.Empty;

    public ApplicationUser TeacherUser { get; set; } = null!;

    // Days in the organization's time zone, both included.
    public DateOnly PeriodFrom { get; set; }

    public DateOnly PeriodTo { get; set; }

    public PayslipMethod Method { get; set; }

    public decimal? Percent { get; set; }

    // What the teacher's groups collected in the period, after ClassBridge's
    // fee, when the payslip was sent.
    public decimal BaseNetEgp { get; set; }

    public decimal AmountEgp { get; set; }

    public string? Note { get; set; }

    public string CreatedByUserId { get; set; } = string.Empty;

    public DateTime SentAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? PaidAtUtc { get; set; }

    public string? PaidByUserId { get; set; }

    public DateTime? CancelledAtUtc { get; set; }

    public ICollection<PayslipLine> Lines { get; set; } = new List<PayslipLine>();
}

// One group's share of a payslip's base, kept as it was that day.
public class PayslipLine
{
    public int Id { get; set; }

    public int PayslipId { get; set; }

    public Payslip Payslip { get; set; } = null!;

    public int GroupId { get; set; }

    public string GroupName { get; set; } = string.Empty;

    public decimal NetEgp { get; set; }
}

// Sent by the organization to all of it, one teacher's people, or one group.
public class OrganizationAnnouncement
{
    public int Id { get; set; }

    public int OrganizationId { get; set; }

    public Organization Organization { get; set; } = null!;

    // Both targets null: the whole organization.
    public string? TargetTeacherUserId { get; set; }

    public int? TargetGroupId { get; set; }

    public Group? TargetGroup { get; set; }

    // False: teachers and assistants only.
    public bool IncludeFamilies { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    public DateTime PublishedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? ArchivedAtUtc { get; set; }

    public string CreatedByUserId { get; set; } = string.Empty;
}

// The organization asks a teacher to change one of their group's prices.
public class GroupPriceRequest
{
    public int Id { get; set; }

    public int OrganizationId { get; set; }

    public Organization Organization { get; set; } = null!;

    public int GroupId { get; set; }

    public Group Group { get; set; } = null!;

    public string TeacherUserId { get; set; } = string.Empty;

    public BillingInterval BillingInterval { get; set; }

    public decimal OldFeeEgp { get; set; }

    public decimal RequestedFeeEgp { get; set; }

    public string? Note { get; set; }

    public PriceRequestStatus Status { get; set; } = PriceRequestStatus.Pending;

    public string RequestedByUserId { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? AnsweredAtUtc { get; set; }

    public string? AnswerNote { get; set; }

    public byte[] RowVersion { get; set; } = [];
}

// One change made to an organization. Rows are only ever added.
public class OrganizationAuditEntry
{
    public long Id { get; set; }

    public int OrganizationId { get; set; }

    public string ActorUserId { get; set; } = string.Empty;

    public string Action { get; set; } = string.Empty;

    public string TargetType { get; set; } = string.Empty;

    public string? TargetId { get; set; }

    public string? TargetName { get; set; }

    public string? Details { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
