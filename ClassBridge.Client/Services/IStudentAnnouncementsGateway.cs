using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

// The student's home page: the latest announcements from their groups.
public interface IStudentAnnouncementsGateway
{
    Task<List<StudentAnnouncementItem>> GetLatestAsync(int take = 10);
}

public sealed class StudentAnnouncementItem
{
    public int Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    // Who wrote it.
    public string AuthorName { get; set; } = string.Empty;

    // The group it was sent to; for an announcement to all groups, the student's own groups of that teacher.
    public string GroupName { get; set; } = string.Empty;

    public DateTime PublishedAtUtc { get; set; }
}
