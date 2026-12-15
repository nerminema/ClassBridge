using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IQuizAttemptGateway
{
    Task<QuizAttemptsResponse?> GetAttemptsAsync(int quizId);

    // Marks the submitted attempts again with the current rules. With
    // apply false nothing is saved: it shows what would change.
    Task<QuizRemarkResult?> RemarkAsync(int quizId, bool apply);
}