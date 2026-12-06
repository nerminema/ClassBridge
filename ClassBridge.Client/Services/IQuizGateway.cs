using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IQuizGateway
{
    Task<QuizListResponse> GetQuizzesAsync(
        string? search,
        QuizStatus? status,
        int page = 1,
        int? groupId = null);

    Task<QuizDetails?> GetQuizAsync(int id);

    Task<QuizDetails> CreateQuizAsync(SaveQuizRequest request);

    Task<QuizDetails?> UpdateQuizAsync(int id, SaveQuizRequest request);
}