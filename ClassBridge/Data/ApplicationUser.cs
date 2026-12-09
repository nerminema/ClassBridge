using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;

namespace ClassBridge.Data;

public class ApplicationUser : IdentityUser
{
    [MaxLength(150)]
    public string FullName { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    // Account type chosen at registration: Student, Parent or Teacher.
    [MaxLength(50)]
    public string? RequestedRole { get; set; }

    // Matches the existing "RegistrationStatus int not null" column.
    public int? RegistrationStatus { get; set; }

    [MaxLength(30)]
    public string? ParentPhoneNumber { get; set; }

    // Only the generated file name is stored, never a user-supplied path.
    [MaxLength(260)]
    public string? ProfilePictureFileName { get; set; }
    // The parent (or teacher) account this student is linked to.
    [MaxLength(450)]
    public string? ParentUserId { get; set; }

    // See ParentLinks: None, Pending, Confirmed or Declined.
    public int ParentLinkStatus { get; set; }

    // Set by a platform admin. A disabled account cannot sign in.
    public bool IsDisabled { get; set; }

    public DateTime? DisabledAtUtc { get; set; }
}
  