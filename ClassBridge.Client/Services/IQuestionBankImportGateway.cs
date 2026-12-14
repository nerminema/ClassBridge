using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IQuestionBankImportGateway
{
    // Takes the text out of an uploaded file. Nothing is saved.
    Task<BankImportRequest?> ReadFileAsync(int lessonId, BankFileRequest file);

    Task<BankImportPreview?> PreviewAsync(
        int lessonId,
        BankImportRequest request);

    Task<BankImportResult?> ImportAsync(
        int lessonId,
        BankImportRequest request);
}
