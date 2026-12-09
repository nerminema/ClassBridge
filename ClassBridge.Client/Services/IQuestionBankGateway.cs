using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IQuestionBankGateway
{
    Task<QuestionBankResponse?> GetBankAsync(
        int lessonId,
        QuestionType? type = null);

    Task<BankItemDetails?> GetItemAsync(int lessonId, int itemId);

    Task<BankItemDetails?> CreateItemAsync(
        int lessonId,
        SaveQuestionRequest request);

    Task<BankItemDetails?> UpdateItemAsync(
        int lessonId,
        int itemId,
        SaveQuestionRequest request);

    Task<bool> DeleteItemAsync(int lessonId, int itemId);
}