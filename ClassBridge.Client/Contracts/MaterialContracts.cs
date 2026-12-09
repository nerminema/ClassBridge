using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Client.Contracts;

// Shared by the server (validation) and the browser (early feedback).
// Lesson materials have no size limit: teachers upload full lesson videos.
public static class MaterialLimits
{
    public static readonly string[] VideoExtensions =
    [
        ".mp4", ".m4v", ".webm", ".mov", ".mkv", ".avi"
    ];

    public static readonly string[] AllowedExtensions =
    [
        ".pdf", ".doc", ".docx", ".ppt", ".pptx",
        ".xls", ".xlsx", ".txt",
        ".png", ".jpg", ".jpeg",
        .. VideoExtensions
    ];

    // Formats every major browser plays in a <video> tag.
    public static readonly string[] PlayableVideoExtensions =
    [
        ".mp4", ".m4v", ".webm", ".mov"
    ];

    public static bool IsVideo(string fileName) =>
        VideoExtensions.Contains(Path.GetExtension(fileName).ToLowerInvariant());

    public static bool IsPlayableVideo(string fileName) =>
        PlayableVideoExtensions.Contains(Path.GetExtension(fileName).ToLowerInvariant());

    public static string AcceptAttribute =>
        string.Join(",", AllowedExtensions);
}

public class UpdateMaterialRequest
{
    [Required(ErrorMessage = "Title is required.")]
    [StringLength(200, MinimumLength = 2,
        ErrorMessage = "Title must be between 2 and 200 characters.")]
    public string Title { get; set; } = string.Empty;

    public bool IsPublished { get; set; }
}