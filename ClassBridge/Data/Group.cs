using ClassBridge.Client.Contracts;
using ClassBridge.Data;

namespace ClassBridge.Models;

// A teaching group (class, subject course or cohort) inside a teacher's
// workspace. Lessons, sessions, announcements, homework and quizzes can
// belong to one group.
public class Group
{
    public int Id { get; set; }

    public int WorkspaceId { get; set; }

    public Workspace Workspace { get; set; } = null!;

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    // Optional tags from the workspace's subjects and terms.
    public int? SubjectId { get; set; }

    public Subject? Subject { get; set; }

    public int? TermId { get; set; }

    public AcademicTerm? Term { get; set; }

    // The teacher who created the group. Only they change its settings.
    public string OwnerUserId { get; set; } = string.Empty;

    public ApplicationUser OwnerUser { get; set; } = null!;

    // Archived groups are read-only and hidden from pickers.
    public bool IsArchived { get; set; }

    // What a student pays to join, and again at every renewal (EGP). For a
    // one-time group it is paid once; for a per-lesson group it is the
    // default price of each lesson and joining is free.
    public decimal JoinFeeEgp { get; set; } = GroupPricing.MinFeeEgp;

    public BillingInterval BillingInterval { get; set; } = BillingInterval.Monthly;

    // Day of the month (1-28) when every student's subscription renews, or
    // the weekday (1 = Monday ... 7 = Sunday) for weekly groups.
    public int RenewalDay { get; set; } = 1;

    // The teacher's earnings stay on hold until this many students have
    // paid. Once reached, PayoutUnlockedAtUtc is set and stays set.
    // Only platform admins change it.
    public int MinStudentsForPayout { get; set; } = ClassBridge.Client.Contracts.GroupPricing.DefaultMinStudents;

    public DateTime? PayoutUnlockedAtUtc { get; set; }

    // How codes are made for students who join through the link: the prefix
    // followed by a running number that starts at StudentCodeStart (its
    // length keeps the leading zeros, "001"). No start means a random code.
    public string? StudentCodePrefix { get; set; }

    public string? StudentCodeStart { get; set; }

    // The secret in the group link (/join/{token}). Anyone signed in as a
    // student who has it can pay and join, so the teacher can replace it.
    public string JoinToken { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? UpdatedAtUtc { get; set; }

    // Set by a platform admin. A suspended group takes no payments and its
    // students cannot open its work until it is reactivated.
    public DateTime? SuspendedAtUtc { get; set; }

    public string? SuspensionReason { get; set; }

    public ICollection<GroupMember> Members { get; set; }
        = new List<GroupMember>();
}

// The group role lives here, not on the account.
public class GroupMember
{
    public AttendanceAccess AttendanceLevel { get; set; } = AttendanceAccess.Correct;
    public bool ManageStudents { get; set; } = true;

    public int Id { get; set; }

    public int GroupId { get; set; }

    public Group Group { get; set; } = null!;

    public string UserId { get; set; } = string.Empty;

    public ApplicationUser User { get; set; } = null!;

    public GroupRole Role { get; set; }

    public GroupMemberStatus Status { get; set; } = GroupMemberStatus.Active;

    public DateTime JoinedAtUtc { get; set; } = DateTime.UtcNow;

    // When the member was removed, banned or moved to another group.
    // Cleared when they come back. Null for rows from before it existed.
    public DateTime? LeftAtUtc { get; set; }

    // Students only: access is paid up to this moment (the next renewal
    // day). Staff have no subscription, so it stays null for them.
    public DateTime? PaidUntilUtc { get; set; }

    // The PaidUntilUtc each notice was sent for, so the reminder worker
    // sends "renews soon" and "access locked" once per billing cycle.
    public DateTime? RenewalReminderForUtc { get; set; }

    public DateTime? LapseNoticeForUtc { get; set; }
}
