using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IQuizPublishGateway
{
    Task<QuizPreview?> GetPreviewAsync(int id);

    Task<QuizPreview?> SetPublishedAsync(int id, bool publish);
}