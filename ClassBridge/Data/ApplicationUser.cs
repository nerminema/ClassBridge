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
}
  