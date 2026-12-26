using ClassBridge.Models;

namespace ClassBridge.Data;

// How long a lesson's video has played in front of a student. Half the
// video's length unlocks their attendance code (LessonAttendanceService).
public class LessonWatch
{
    public int Id { get; set; }

    public int WorkspaceId { get; set; }

    public Workspace Workspace { get; set; } = null!;

    public int LessonId { get; set; }

    public int StudentId { get; set; }

    // Counted by the server's clock, never by what the browser claims.
    public int WatchedMs { get; set; }

    public DateTime LastSeenAtUtc { get; set; }
}
