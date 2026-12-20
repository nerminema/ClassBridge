using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Client.Contracts;

// A reference file the teacher attaches to an assignment (a worksheet, a
// reading). Separate from what a student hands back.
public sealed class AssignmentMaterialItem
{
    public int Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public string FileName { get; set; } = string.Empty;

    public long SizeBytes { get; set; }
}

public static class AssignmentMaterialLimits
{
    public const int MaxFiles = 10;

    // Reference files for homework; large videos belong on the lesson
    // instead, where the player and quality menu support them.
    public const long MaxFileBytes = 25 * 1024 * 1024;

    public static readonly string[] AllowedExtensions =
    [
        ".pdf", ".doc", ".docx", ".ppt", ".pptx",
        ".xls", ".xlsx", ".txt",
        ".png", ".jpg", ".jpeg"
    ];

    public static string AcceptAttribute =>
        string.Join(",", AllowedExtensions);
}

public sealed class AssignmentListItem
{
    public int Id { get; set; }

    // Null means every student in the workspace gets the homework.
    public int? GroupId { get; set; }

    public string? GroupName { get; set; }

    public string Title { get; set; } = string.Empty;

    public DateTime DueAtUtc { get; set; }

    public decimal MaxScore { get; set; }

    public bool IsPublished { get; set; }
}

public sealed class AssignmentListResponse
{
    public List<AssignmentListItem> Items { get; set; } = [];

    public int TotalCount { get; set; }

    public int Page { get; set; }

    public int PageSize { get; set; }
}

public sealed class AssignmentDetails
{
    public string? GoogleEditorUrl { get; set; }
    public int Id { get; set; }

    public int? GroupId { get; set; }

    public string? GroupName { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Instructions { get; set; } = string.Empty;

    public DateTime DueAtUtc { get; set; }

    public decimal MaxScore { get; set; }

    public bool AllowLateSubmissions { get; set; }

    public int LatePenaltyPercent { get; set; }

    public bool IsPublished { get; set; }

    // Homework done in an interactive ebook, and its pages ("1-3,5").
    public int? EbookId { get; set; }

    public string? EbookPages { get; set; }

    public List<AssignmentMaterialItem> Materials { get; set; } = [];
}

public sealed class SaveAssignmentRequest
{
    [StringLength(2048)] public string? GoogleEditorUrl { get; set; }
    // Leave empty to give the homework to every student in the workspace.
    public int? GroupId { get; set; }

    [Required(ErrorMessage = "Title is required.")]
    [StringLength(200, ErrorMessage = "Title cannot exceed 200 characters.")]
    public string Title { get; set; } = string.Empty;

    [StringLength(4000, ErrorMessage = "Instructions cannot exceed 4000 characters.")]
    public string Instructions { get; set; } = string.Empty;

    public DateTime DueAtUtc { get; set; } = DateTime.UtcNow.Date.AddDays(7);

    [Range(typeof(decimal), "0.01", "1000",
        ErrorMessage = "Max score must be between 0.01 and 1000.")]
    public decimal MaxScore { get; set; } = 10;

    public bool AllowLateSubmissions { get; set; }

    [Range(0, 100, ErrorMessage = "Late penalty must be between 0 and 100.")]
    public int LatePenaltyPercent { get; set; }

    public bool IsPublished { get; set; }

    // Do the homework in an interactive ebook: which one, and which pages.
    // The max score then comes from the points on those pages.
    public int? EbookId { get; set; }

    [StringLength(200)]
    public string? EbookPages { get; set; }
}