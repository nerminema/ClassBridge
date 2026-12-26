using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

// QR attendance on a lesson. baseUri is the address the codes point at.
public interface ILessonAttendanceGateway
{
    // The teacher's or assistant's view; null when they take no attendance
    // for the lesson.
    Task<LessonAttendanceSheet?> GetSheetAsync(int lessonId, string baseUri);

    // What a student sees under the video; null when there is nothing to show.
    Task<LessonWatchState?> GetWatchAsync(int lessonId, string baseUri);

    Task<LessonWatchState?> ReportWatchingAsync(int lessonId, bool watched, string baseUri);

    Task<LessonWatchState?> MarkWatchedAsync(int lessonId, string baseUri);
}
