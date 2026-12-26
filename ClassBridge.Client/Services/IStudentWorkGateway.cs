using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

// The student's side of a group: lessons, homework and quizzes.
public interface IStudentWorkGateway
{
    // Homework, quizzes and grades across all the student's groups.
    Task<StudentProgressResponse> GetProgressAsync();

    // Null when the work does not exist or the student may not see it.
    Task<StudentLessonView?> GetLessonAsync(int lessonId);

    Task<StudentHomeworkView?> GetHomeworkAsync(int assignmentId);

    // The text, the earlier files to keep and the new files. The caller
    // disposes the upload streams after the call.
    Task<StudentHomeworkView> SubmitHomeworkAsync(
        int assignmentId,
        SubmitHomeworkRequest request,
        IReadOnlyList<HomeworkUpload> uploads);

    Task<StudentQuizView?> GetQuizAsync(int quizId);

    // Starts a new attempt, or returns the one still open.
    Task<StudentAttemptView> StartAttemptAsync(int quizId);

    Task<StudentAttemptView?> GetAttemptAsync(int attemptId);

    Task SaveAnswersAsync(int attemptId, SaveAttemptAnswersRequest request);

    Task<StudentAttemptSummary> SubmitAttemptAsync(
        int attemptId,
        SaveAttemptAnswersRequest request);

    // The student left the running quiz, or came back to it.
    Task<QuizAwayState> ReportAwayAsync(int attemptId, QuizAwayReport report);
}
