using System.ComponentModel.DataAnnotations;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Models;

// The log of every correction made to a saved attendance record.
public class AttendanceChange
{
    public int Id { get; set; }

    public int RecordId { get; set; }

    public AttendanceRecord Record { get; set; } = null!;

    public AttendanceStatus OldStatus { get; set; }

    public AttendanceStatus NewStatus { get; set; }

    [MaxLength(AttendanceLimits.MaxReasonLength)]
    public string Reason { get; set; } = string.Empty;

    [MaxLength(450)]
    public string ChangedByUserId { get; set; } = string.Empty;

    public DateTime ChangedAtUtc { get; set; } = DateTime.UtcNow;
}