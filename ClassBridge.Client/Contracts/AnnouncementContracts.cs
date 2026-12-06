using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Client.Contracts;

public enum AnnouncementStatusFilter
{
    All = 0,
    Draft = 1,
    Published = 2
}

public class AnnouncementItem
{
    public int Id { get; set; }

    // Null means the announcement is for all groups.
    public int? GroupId { get; set; }

    public string? GroupName { get; set; }

    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public bool IsPublished { get; set; }
    public DateTime? PublishedAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}

public class AnnouncementListResponse
{
    public List<AnnouncementItem> Items { get; set; } = [];
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
}

public class SaveAnnouncementRequest
{
    // Leave empty to send the announcement to all groups.
    [Range(1, int.MaxValue, ErrorMessage = "Select a valid group.")]
    public int? GroupId { get; set; }

    [Required(ErrorMessage = "Title is required.")]
    [StringLength(150, MinimumLength = 2,
        ErrorMessage = "Title must be between 2 and 150 characters.")]
    public string Title { get; set; } = string.Empty;

    [Required(ErrorMessage = "Message is required.")]
    [StringLength(4000, MinimumLength = 2,
        ErrorMessage = "Message must be between 2 and 4000 characters.")]
    public string Body { get; set; } = string.Empty;
}