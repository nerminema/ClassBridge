using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Client.Contracts;

// The role a person holds inside one group. It lives on the membership,
// not on the account, so the same person can be a student in one group
// and an assistant in another.
public enum GroupRole
{
    Teacher = 1,
    Assistant = 2,
    Student = 3
}

public enum GroupMemberStatus
{
    Active = 1,
    Pending = 2,
    Banned = 3,
    Removed = 4
}

// Limits for what a teacher can charge. Kept in one place so the form,
// the validation and the database defaults agree.
public static class GroupPricing
{
    public const decimal MinFeeEgp = 200m;

    public const decimal MaxFeeEgp = 100000m;

    public const int MinRenewalDay = 1;

    // Stops at 28 so the renewal day exists in every month.
    public const int MaxRenewalDay = 28;

    public const int MaxMinStudents = 1000;
}

// One card on "My groups".
public sealed class GroupCard
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public GroupRole Role { get; set; }

    public int MemberCount { get; set; }

    public bool IsArchived { get; set; }
}

// A group for pickers (lessons, sessions, homework, quizzes...).
public sealed class GroupOption
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;
}

public sealed class GroupDetails
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public bool IsArchived { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public int MemberCount { get; set; }

    // The viewer's own role in the group.
    public GroupRole MyRole { get; set; }

    // True for the teacher who owns the group: settings and editing.
    public bool IsOwner { get; set; }

    public bool IsStaff =>
        MyRole is GroupRole.Teacher or GroupRole.Assistant;

    public decimal JoinFeeEgp { get; set; }

    public int RenewalDay { get; set; }

    public int MinStudentsForPayout { get; set; }

    // The next renewal day, counted from now.
    public DateTime NextRenewalUtc { get; set; }

    // Owner only: the path of the group link, e.g. /join/3f9a...
    public string? JoinPath { get; set; }

    // Students only: the viewer's own subscription.
    public DateTime? PaidUntilUtc { get; set; }

    // The paid period has ended: the classroom stays closed until renewed.
    public bool SubscriptionExpired { get; set; }

    // Renewal opens a week before the paid period ends.
    public bool CanRenew { get; set; }
}

public sealed class SaveGroupRequest
{
    [Required(ErrorMessage = "Group name is required.")]
    [StringLength(100, ErrorMessage = "Group name cannot exceed 100 characters.")]
    public string Name { get; set; } = string.Empty;

    [StringLength(500, ErrorMessage = "Description cannot exceed 500 characters.")]
    public string? Description { get; set; }

    // double on purpose: RangeAttribute compares decimals through double.
    // Keep these numbers in step with GroupPricing.
    [Range(200d, 100000d,
        ErrorMessage = "The joining fee must be between 200 and 100,000 EGP.")]
    public decimal JoinFeeEgp { get; set; } = GroupPricing.MinFeeEgp;

    [Range(1, 28, ErrorMessage = "Choose a renewal day between 1 and 28.")]
    public int RenewalDay { get; set; } = 1;

    [Range(1, 1000,
        ErrorMessage = "The minimum number of students must be between 1 and 1000.")]
    public int MinStudentsForPayout { get; set; } = 1;
}

// What a student sees when they open a group link.
public enum GroupJoinState
{
    // Not a member yet: can pay and join.
    CanJoin = 1,

    // Already a member with a paid subscription.
    AlreadyMember = 2,

    // A member whose paid period ended or is about to end.
    NeedsRenewal = 3,

    Banned = 4,

    // The group is archived.
    Closed = 5,

    // Teachers, assistants and parents cannot join with a link.
    NotAStudent = 6
}

public sealed class GroupJoinInfo
{
    public int GroupId { get; set; }

    public string GroupName { get; set; } = string.Empty;

    public string? Description { get; set; }

    public string TeacherName { get; set; } = string.Empty;

    public decimal FeeEgp { get; set; }

    public int RenewalDay { get; set; }

    // Where the paid period would end if the student paid now.
    public DateTime PaidUntilIfPaidNowUtc { get; set; }

    public GroupJoinState State { get; set; }
}

public sealed class GroupJoinResult
{
    public int GroupId { get; set; }

    public decimal AmountEgp { get; set; }

    public DateTime PaidUntilUtc { get; set; }

    public string? Reference { get; set; }
}

// The teacher's money for one group.
public sealed class GroupEarnings
{
    public decimal TotalCollectedEgp { get; set; }

    // Students whose current paid period is covered by a payment.
    public int PayingStudents { get; set; }

    public int MinStudentsForPayout { get; set; }

    // True once the minimum was reached; it stays true after that.
    public bool PayoutUnlocked { get; set; }

    public decimal AvailableEgp { get; set; }

    public decimal HeldEgp { get; set; }

    public int PaymentCount { get; set; }
}

public sealed class GroupMemberItem
{
    public string UserId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? Email { get; set; }

    public GroupRole Role { get; set; }

    public GroupMemberStatus Status { get; set; }

    public DateTime JoinedAtUtc { get; set; }

    // Filled for the viewer: which actions the buttons may offer.
    public bool CanManage { get; set; }
}

// Workspace students with a login who are not active in the group yet.
public sealed class GroupCandidate
{
    public string UserId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? StudentCode { get; set; }
}

public sealed class AddGroupMemberRequest
{
    // Pick a student from the candidates list...
    public string? UserId { get; set; }

    // ...or type the email of an existing account.
    [EmailAddress(ErrorMessage = "Enter a valid email address.")]
    [StringLength(256)]
    public string? Email { get; set; }

    public GroupRole Role { get; set; } = GroupRole.Student;
}

public enum GroupMemberAction
{
    MakeAssistant = 1,
    RemoveAssistant = 2,
    Remove = 3,
    Ban = 4,
    Unban = 5
}

// G3 Classroom: everything that belongs to the group.
public sealed class ClassroomResponse
{
    public List<ClassroomLesson> Lessons { get; set; } = [];

    public List<ClassroomSession> UpcomingSessions { get; set; } = [];

    public List<ClassroomAssignment> Assignments { get; set; } = [];

    public List<ClassroomQuiz> Quizzes { get; set; } = [];

    public List<ClassroomAnnouncement> Announcements { get; set; } = [];
}

public sealed class ClassroomLesson
{
    public int Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public string? Summary { get; set; }

    public int MaterialCount { get; set; }

    public DateTime CreatedAtUtc { get; set; }
}

public sealed class ClassroomSession
{
    public int Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public DateTime StartsAtUtc { get; set; }

    public DateTime EndsAtUtc { get; set; }

    public string? Location { get; set; }

    public bool IsCancelled { get; set; }
}

public sealed class ClassroomAssignment
{
    public int Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public DateTime DueAtUtc { get; set; }

    public decimal MaxScore { get; set; }

    public bool IsPublished { get; set; }
}

public sealed class ClassroomQuiz
{
    public int Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public DateTime AvailableFromUtc { get; set; }

    public DateTime AvailableUntilUtc { get; set; }

    public bool IsPublished { get; set; }
}

// Moves a student to another group of the same workspace. Their paid
// period comes with them, so they do not pay twice.
public sealed class TransferMemberRequest
{
    [Range(1, int.MaxValue, ErrorMessage = "Choose the group to move the student to.")]
    public int TargetGroupId { get; set; }
}

// What the Publish results button did.
public sealed class PublishQuizResultsResult
{
    // Graded attempts that became visible to students just now.
    public int Published { get; set; }

    // Attempts that are not graded yet (still being taken or marked).
    public int Waiting { get; set; }
}

public sealed class ClassroomAnnouncement
{
    public int Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    // False when it was sent to all groups rather than this one.
    public bool IsForThisGroup { get; set; }

    public DateTime? PublishedAtUtc { get; set; }
}
