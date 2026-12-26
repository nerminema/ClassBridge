namespace ClassBridge.Client.Contracts;

// QR attendance on a lesson: what the teacher or assistant sees on the
// lesson page, and what a student sees under a lesson's video.

public sealed class LessonAttendanceSheet
{
    // A lesson that is not for a group takes no attendance.
    public bool HasGroup { get; set; } = true;

    public bool HasVideo { get; set; }

    // A video whose file does not say how long it is: students cannot
    // unlock their code from it.
    public bool VideoLengthUnknown { get; set; }

    // The code to show in class: only for a lesson without video, and only
    // for someone who may take attendance.
    public string? CodeSvg { get; set; }

    public string? Link { get; set; }

    // Why attendance cannot be taken for this lesson.
    public string? Problem { get; set; }

    public string ZoneId { get; set; } = "UTC";

    public int StudentCount { get; set; }

    // Who is marked so far, newest first.
    public List<LessonAttendanceMark> Marks { get; set; } = [];
}

public sealed class LessonAttendanceMark
{
    public int StudentId { get; set; }

    public string StudentName { get; set; } = string.Empty;

    public string? StudentCode { get; set; }

    public AttendanceStatus Status { get; set; }

    public AttendanceMethod Method { get; set; }

    public DateTime MarkedAtUtc { get; set; }
}

public sealed class LessonWatchState
{
    // Half of the lesson's video time.
    public int RequiredSeconds { get; set; }

    public int WatchedSeconds { get; set; }

    public bool IsUnlocked { get; set; }

    public bool IsMarked { get; set; }

    public AttendanceStatus? Status { get; set; }

    // The student's own code, only while it is unlocked and unused.
    public string? CodeSvg { get; set; }

    public string? Link { get; set; }

    public string? Problem { get; set; }
}
