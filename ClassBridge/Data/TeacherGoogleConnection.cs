using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ClassBridge.Data;

public sealed class TeacherGoogleConnection
{
    [Key, ForeignKey(nameof(Teacher))]
    public string TeacherId { get; set; } = "";
    public ApplicationUser Teacher { get; set; } = null!;
    public string Email { get; set; } = "";
    public string ProtectedRefreshToken { get; set; } = "";
    public Guid Version { get; set; }
}
