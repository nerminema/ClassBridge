namespace ClassBridge.Models;

// A lower-resolution encode of a lesson video, made in the background after
// it is published (see VideoTranscodeService), so the player can offer a
// quality menu. The original upload is always the "Auto" choice and is
// never replaced.
public class MaterialVariant
{
    public int Id { get; set; }

    public int MaterialId { get; set; }

    public LessonMaterial Material { get; set; } = null!;

    // The encode's vertical resolution, e.g. 480 or 720.
    public int Height { get; set; }

    // Shown in the player's menu, e.g. "480p".
    public string Label { get; set; } = string.Empty;

    // The name of the encoded file in the database (see DbFileStore).
    public string StoredFileName { get; set; } = string.Empty;

    public long SizeBytes { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
