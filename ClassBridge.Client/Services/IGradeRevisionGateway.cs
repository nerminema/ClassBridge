using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IGradeRevisionGateway
{
    Task<List<GradeRevisionItem>> GetAsync(string type, int recordId);

    Task ReviseAsync(string type, int recordId, ReviseGradeRequest request);
}