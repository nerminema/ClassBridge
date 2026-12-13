using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Client.Contracts;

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
}