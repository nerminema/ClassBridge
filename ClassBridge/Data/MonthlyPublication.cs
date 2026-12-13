using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Models;

// Keep exactly the report the teacher reviewed. A corrected publication replaces it.
[Index(nameof(WorkspaceId), nameof(StudentId), nameof(ParentId), nameof(Month), IsUnique = true)]
public sealed class MonthlyPublication
{
    public int Id { get; set; }
    public int WorkspaceId { get; set; }
    public int StudentId { get; set; }
    [MaxLength(450)] public string ChildId { get; set; } = "";
    [MaxLength(450)] public string ParentId { get; set; } = "";
    public DateOnly Month { get; set; }
    public DateTime PublishedUtc { get; set; }
    [ConcurrencyCheck] public Guid Revision { get; set; }
    public string Snapshot { get; set; } = "";
}
