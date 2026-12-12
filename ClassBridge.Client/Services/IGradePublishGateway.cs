using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IGradePublishGateway
{
    Task PublishAsync(PublishGradesRequest request);
}