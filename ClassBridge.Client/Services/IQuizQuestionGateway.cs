using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IQuizQuestionGateway
{
    Task<QuizQuestionsResponse?> GetQuestionsAsync(int quizId);

    Task<QuestionDetails?> GetQuestionAsync(int quizId, int questionId);

    Task<QuestionDetails?> CreateQuestionAsync(
        int quizId,
        SaveQuestionRequest request);

    Task<QuestionDetails?> UpdateQuestionAsync(
        int quizId,
        int questionId,
        SaveQuestionRequest request);

    Task<bool> DeleteQuestionAsync(int quizId, int questionId);

    Task<QuizQuestionsResponse?> MoveQuestionAsync(
        int quizId,
        int questionId,
        bool up);
}