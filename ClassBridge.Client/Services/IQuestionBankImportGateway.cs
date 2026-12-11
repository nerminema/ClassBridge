using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IQuestionBankImportGateway
{
    Task<BankImportPreview?> PreviewAsync(int lessonId, string csv);

    Task<BankImportResult?> ImportAsync(int lessonId, string csv);
}