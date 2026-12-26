using ClassBridge.Data;

namespace ClassBridge.Models;

public class Workspace
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    [System.ComponentModel.DataAnnotations.MaxLength(254)]
    public string? ContactEmail { get; set; }

    [System.ComponentModel.DataAnnotations.MaxLength(30)]
    public string? ContactPhone { get; set; }

    [System.ComponentModel.DataAnnotations.MaxLength(250)]
    public string? Address { get; set; }

    public byte[]? LogoPng { get; set; }

    [System.ComponentModel.DataAnnotations.ConcurrencyCheck]
    public Guid? SettingsVersion { get; set; }

    public int AttendanceThreshold { get; set; } = 85;

    // An admin-granted discount, in percentage points, off the platform's
    // standard fee for every payment this teacher's groups collect. Null
    // means no discount: the standard fee applies.
    public decimal? PlatformFeeDiscountPercent { get; set; }

    [System.ComponentModel.DataAnnotations.MaxLength(64)]
    public string TimeZoneId { get; set; } = "Africa/Cairo";

    public string OwnerUserId { get; set; } = string.Empty;

    public ApplicationUser OwnerUser { get; set; } = null!;

    // Set for the workspace of an organization's teacher; null when independent.
    public int? OrganizationId { get; set; }

    public Organization? Organization { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public ICollection<WorkspaceMember> Members { get; set; }
        = new List<WorkspaceMember>();

    public ICollection<Student> Students { get; set; }
        = new List<Student>();
}