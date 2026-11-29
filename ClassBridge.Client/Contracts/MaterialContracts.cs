using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Client.Contracts;

// Shared by the server (validation) and the browser (early feedback).
public static class MaterialLimits
{
    public const long MaxSizeBytes = 20 * 1024 * 1024; // 20 MB

    public static readonly string[] AllowedExtensions =
    [
        ".pdf", ".doc", ".docx", ".ppt", ".pptx",
        ".xls", ".xlsx", ".txt",
        ".png", ".jpg", ".jpeg"
    ];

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