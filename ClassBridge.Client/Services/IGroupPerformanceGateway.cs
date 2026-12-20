using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

// Server-only (like IEbookGateway): every page runs in InteractiveServer.
public interface IGroupPerformanceGateway
{
    // Null when the caller is not the group's teacher or an assistant.
    Task<PerformanceSummary?> GetAsync(int groupId);
}
