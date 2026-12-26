using ClassBridge.Data;

namespace ClassBridge.Models;

public class LessonMaterial
{
    public int Id { get; set; }

    public int WorkspaceId { get; set; }

    public Workspace Workspace { get; set; } = null!;

    public int LessonId { get; set; }

    public Lesson Lesson { get; set; } = null!;

    public string Title { get; set; } = string.Empty;

    // The original name of the uploaded file.
    public string FileName { get; set; } = string.Empty;

    public string ContentType { get; set; } = string.Empty;

    public long SizeBytes { get; set; }

    // The name of the file on disk. The file is stored outside wwwroot.
    public string StoredFileName { get; set; } = string.Empty;

    public bool IsPublished { get; set; }

    public DateTime? PublishedAtUtc { get; set; }

    public DateTime UploadedAtUtc { get; set; } = DateTime.UtcNow;

    public string? UploadedByUserId { get; set; }

    public ApplicationUser? UploadedByUser { get; set; }

    // True once VideoTranscodeService has attempted lower-resolution
    // encodes for this video (whether or not any were made) - so it is
    // only ever picked up once.
    public bool VariantsReady { get; set; }

    // A video's length, read from the file the first time attendance needs
    // it. Null = not read yet, 0 = the file does not say.
    public int? DurationSeconds { get; set; }

    public ICollection<MaterialVariant> Variants { get; set; }
        = new List<MaterialVariant>();
}