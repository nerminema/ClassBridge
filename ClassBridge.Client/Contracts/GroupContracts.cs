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
}

public sealed class SaveGroupRequest
{
    [Required(ErrorMessage = "Group name is required.")]
    [StringLength(100, ErrorMessage = "Group name cannot exceed 100 characters.")]
    public string Name { get; set; } = string.Empty;

    [StringLength(500, ErrorMessage = "Description cannot exceed 500 characters.")]
    public string? Description { get; set; }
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

public sealed class ClassroomAnnouncement
{
    public int Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    // False when it was sent to all groups rather than this one.
    public bool IsForThisGroup { get; set; }

    public DateTime? PublishedAtUtc { get; set; }
}
