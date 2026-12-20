using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Client.Contracts;

public sealed class MaterialListItem
{
    public int Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public string FileName { get; set; } = string.Empty;

    public long SizeBytes { get; set; }

    public bool IsPublished { get; set; }

    // Lower-resolution encodes, highest first (e.g. "720p", "480p"), made
    // in the background after publishing. Empty until ready, or for
    // anything that isn't a video.
    public List<string> Qualities { get; set; } = [];

    // The interactive version of a PDF, once the teacher made one.
    public int? EbookId { get; set; }

    // Processing, Ready or Failed.
    public string? EbookStatus { get; set; }

    public bool EbookPublished { get; set; }

    public bool IsPdf =>
        FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
}

public sealed class LessonListItem
{
    public int Id { get; set; }

    // Null only for lessons created before groups existed.
    public int? GroupId { get; set; }

    public string? GroupName { get; set; }

    public int? SessionId { get; set; }

    public string? SessionTitle { get; set; }

    public DateTime? SessionStartsAtUtc { get; set; }

    public string Title { get; set; } = string.Empty;

    public string? Summary { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    // null = the group default, 0 = free, > 0 = sold separately.
    public decimal? PriceEgp { get; set; }

    // What a student actually pays for it (0 = included in the group fee).
    public decimal EffectivePriceEgp { get; set; }

    // Students who bought it.
    public int BuyerCount { get; set; }

    public List<MaterialListItem> Materials { get; set; } = [];
}

public sealed class LessonListResponse
{
    public List<LessonListItem> Items { get; set; } = [];

    public int TotalCount { get; set; }

    public int Page { get; set; }

    public int PageSize { get; set; }
}

public sealed class SaveLessonRequest
{
    [Range(1, int.MaxValue, ErrorMessage = "Select a group.")]
    [Display(Name = "Group")]
    public int GroupId { get; set; }

    [Display(Name = "Session")]
    public int? SessionId { get; set; }

    [Required]
    [StringLength(200, MinimumLength = 2)]
    public string Title { get; set; } = string.Empty;

    [StringLength(4000)]
    public string? Summary { get; set; }

    // null = the group default (included in the fee, or the group's lesson
    // price in a per-lesson group), 0 = free, > 0 = paid separately.
    public decimal? PriceEgp { get; set; }
}