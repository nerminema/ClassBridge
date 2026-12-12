using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IQuizAttemptGateway
{
    Task<QuizAttemptsResponse?> GetAttemptsAsync(int quizId);
}