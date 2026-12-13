using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Client.Contracts;

public sealed class WorkspaceProfile
{
    public const int MaxBytes = 256 * 1024;
    public int Id { get; set; }
    public Guid? Version { get; set; }

    [Required, StringLength(150)]
    public string Name { get; set; } = "";

    [EmailAddress, StringLength(254)]
    public string? ContactEmail { get; set; }

    [Phone, StringLength(30)]
    public string? ContactPhone { get; set; }

    [StringLength(250)]
    public string? Address { get; set; }

    [MaxLength(MaxBytes)]
    public byte[]? LogoPng { get; set; }
}
