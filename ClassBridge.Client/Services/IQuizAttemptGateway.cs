using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IQuizAttemptGateway
{
    Task<QuizAttemptsResponse?> GetAttemptsAsync(int quizId);

    // Marks the submitted attempts again with the current rules. With
    // apply false nothing is saved: it shows what would change.
    Task<QuizRemarkResult?> RemarkAsync(int quizId, bool apply);

    // The camera recording of an open camera quiz attempt. Null when the
    // attempt is not found or was not taken on camera.
    Task<QuizRecordingView?> GetRecordingAsync(int attemptId);
}