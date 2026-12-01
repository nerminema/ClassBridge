using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IQuizGateway
{
    Task<QuizListResponse> GetQuizzesAsync(
        string? search,
        QuizStatus? status,
        int page = 1);
}