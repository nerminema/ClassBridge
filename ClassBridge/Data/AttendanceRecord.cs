using System.ComponentModel.DataAnnotations;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Models;

// One student's attendance for one session.
public class AttendanceRecord
{
    public int Id { get; set; }

    public int WorkspaceId { get; set; }

    public int SessionId { get; set; }

    public int StudentId { get; set; }

    public AttendanceStatus Status { get; set; }

    // Staff, or the student's own QR scan or watched video.
    public AttendanceMethod Method { get; set; }

    [MaxLength(AttendanceLimits.MaxNoteLength)]
    public string? Note { get; set; }

    [MaxLength(450)]
    public string MarkedByUserId { get; set; } = string.Empty;

    public DateTime MarkedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? UpdatedAtUtc { get; set; }

    public List<AttendanceChange> Changes { get; set; } = [];
}