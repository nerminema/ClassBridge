using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Client.Contracts;

public enum AttendanceStatus
{
    Present = 1,
    Absent = 2,
    Late = 3,
    Excused = 4
}

// How a mark was made.
public enum AttendanceMethod
{
    Staff = 0,
    ClassroomQr = 1,
    VideoQr = 2
}

public static class AttendanceLimits
{
    public const int MaxNoteLength = 300;

    public const int MaxReasonLength = 300;

    // The warning appears when attendance falls under this percentage.
    public const decimal LowAttendancePercent = 85m;

    // A student needs at least this many counted sessions before the
    // warning is sent, so one missed first lesson does not read as 0 percent.
    public const int MinSessionsForAlert = 3;

    // The student and parent are told when absences go past this number.
    public const int AbsenceWarningAfter = 3;
}

// A session in the list where the teacher picks which register to open.
public class AttendanceSessionItem
{
    public int SessionId { get; set; }

    public string Title { get; set; } = string.Empty;

    public int? GroupId { get; set; }

    public string? GroupName { get; set; }

    public DateTime StartsAtUtc { get; set; }

    public DateTime EndsAtUtc { get; set; }

    public bool IsCancelled { get; set; }

    // Made for a lesson's attendance code rather than scheduled.
    public bool IsLessonAttendance { get; set; }

    public int StudentCount { get; set; }

    public int MarkedCount { get; set; }
}

// One student line in a register (SCR-36).
public class AttendanceStudentRow
{
    public int StudentId { get; set; }

    public string StudentName { get; set; } = string.Empty;

    public string? StudentCode { get; set; }

    // Null until the student has been marked.
    public AttendanceStatus? Status { get; set; }

    public AttendanceMethod Method { get; set; }

    public string? Note { get; set; }

    // Sent only for a saved absence, to staff who may mark, for the
    // WhatsApp notice.
    public string? ParentPhone { get; set; }
}

public class AttendanceRegister
{
    public AttendanceAccess Level { get; set; }
    public string ZoneId { get; set; } = "Africa/Cairo";
    public int SessionId { get; set; }

    public string Title { get; set; } = string.Empty;

    public string? GroupName { get; set; }

    public DateTime StartsAtUtc { get; set; }

    public DateTime EndsAtUtc { get; set; }

    public bool IsCancelled { get; set; }

    // True when at least one student was already marked.
    public bool IsSaved { get; set; }

    public List<AttendanceStudentRow> Students { get; set; } = [];
}

public class AttendanceEntry
{
    public int StudentId { get; set; }

    public AttendanceStatus Status { get; set; }

    [StringLength(AttendanceLimits.MaxNoteLength)]
    public string? Note { get; set; }
}

public class SaveAttendanceRequest
{
    public List<AttendanceEntry> Entries { get; set; } = [];

    // Required only when the save changes a student who was already marked.
    [StringLength(AttendanceLimits.MaxReasonLength)]
    public string? Reason { get; set; }
}

// One row in the history (SCR-37).
public class AttendanceHistoryItem
{
    public bool CanCorrect { get; set; }
    public int RecordId { get; set; }

    public int SessionId { get; set; }

    public string SessionTitle { get; set; } = string.Empty;

    public DateTime SessionStartsAtUtc { get; set; }

    public string? GroupName { get; set; }

    public int StudentId { get; set; }

    public string StudentName { get; set; } = string.Empty;

    public AttendanceStatus Status { get; set; }

    public AttendanceMethod Method { get; set; }

    public string? Note { get; set; }

    public string MarkedByName { get; set; } = string.Empty;

    public DateTime UpdatedAtUtc { get; set; }

    public bool WasCorrected { get; set; }
}

public class AttendanceHistoryResponse
{
    public List<AttendanceHistoryItem> Items { get; set; } = [];

    public int TotalCount { get; set; }

    public int Page { get; set; }

    public int PageSize { get; set; }
}

public class CorrectAttendanceRequest
{
    public AttendanceStatus Status { get; set; }

    [StringLength(AttendanceLimits.MaxNoteLength)]
    public string? Note { get; set; }

    [Required(ErrorMessage = "A reason is required for a correction.")]
    [StringLength(AttendanceLimits.MaxReasonLength)]
    public string Reason { get; set; } = string.Empty;
}

public class AttendanceChangeItem
{
    public DateTime ChangedAtUtc { get; set; }

    public string ChangedByName { get; set; } = string.Empty;

    public AttendanceStatus OldStatus { get; set; }

    public AttendanceStatus NewStatus { get; set; }

    public string Reason { get; set; } = string.Empty;
}

// One student in the summary (SCR-38).
public sealed record AttendanceClock(string ZoneId = "Africa/Cairo", int Threshold = 85);

public class AttendanceSummaryRow
{
    public int Threshold { get; set; } = 85;
    public string WorkspaceName { get; set; } = "";
    public string ZoneId { get; set; } = "Africa/Cairo";
    public int StudentId { get; set; }

    public string StudentName { get; set; } = string.Empty;

    public string? StudentCode { get; set; }

    public int Present { get; set; }

    public int Absent { get; set; }

    public int Late { get; set; }

    public int Excused { get; set; }

    // Sessions that count toward the percentage: Present, Late and Absent.
    public int CountedSessions => Present + Late + Absent;

    // (Present + Late) / counted sessions. Null when nothing counts yet.
    public decimal? Percent { get; set; }

    public bool IsLow =>
        CountedSessions >= AttendanceLimits.MinSessionsForAlert &&
        (Present + Late) * 100m < Threshold * (decimal)CountedSessions;
}

public class AttendanceSummaryResponse
{
    public List<AttendanceSummaryRow> Rows { get; set; } = [];

    public int SessionCount { get; set; }
}