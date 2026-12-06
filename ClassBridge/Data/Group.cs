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

    // The teacher who created the group. Only they change its settings.
    public string OwnerUserId { get; set; } = string.Empty;

    public ApplicationUser OwnerUser { get; set; } = null!;

    // Archived groups are read-only and hidden from pickers.
    public bool IsArchived { get; set; }

    // What a student pays to join, and again at every renewal (EGP).
    public decimal JoinFeeEgp { get; set; } = GroupPricing.MinFeeEgp;

    // Day of the month (1-28) when every student's subscription renews.
    public int RenewalDay { get; set; } = 1;

    // The teacher's earnings stay on hold until this many students have
    // paid. Once reached, PayoutUnlockedAtUtc is set and stays set.
    public int MinStudentsForPayout { get; set; } = 1;

    public DateTime? PayoutUnlockedAtUtc { get; set; }

    // The secret in the group link (/join/{token}). Anyone signed in as a
    // student who has it can pay and join, so the teacher can replace it.
    public string JoinToken { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? UpdatedAtUtc { get; set; }

    public ICollection<GroupMember> Members { get; set; }
        = new List<GroupMember>();
}

// The group role lives here, not on the account.
public class GroupMember
{
    public int Id { get; set; }

    public int GroupId { get; set; }

    public Group Group { get; set; } = null!;

    public string UserId { get; set; } = string.Empty;

    public ApplicationUser User { get; set; } = null!;

    public GroupRole Role { get; set; }

    public GroupMemberStatus Status { get; set; } = GroupMemberStatus.Active;

    public DateTime JoinedAtUtc { get; set; } = DateTime.UtcNow;

    // Students only: access is paid up to this moment (the next renewal
    // day). Staff have no subscription, so it stays null for them.
    public DateTime? PaidUntilUtc { get; set; }
}
