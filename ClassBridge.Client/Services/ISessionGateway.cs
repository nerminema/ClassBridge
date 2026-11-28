using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface ISessionGateway
{
    Task<List<SessionItem>> GetSessionsAsync(
        DateTime fromUtc,
        DateTime toUtc,
        int? groupId = null);

    Task<SessionItem?> GetSessionAsync(int id);

    Task<SessionItem> CreateSessionAsync(SaveSessionRequest request);

    Task<SessionItem> UpdateSessionAsync(
        int id,
        SaveSessionRequest request);

    Task<SessionItem> CancelSessionAsync(
        int id,
        CancelSessionRequest request);
}