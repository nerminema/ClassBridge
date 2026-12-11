using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IMessagingLimitGateway
{
    Task<MessagingLimitSettings> GetSettingsAsync(CancellationToken cancellationToken = default);

    Task SetDefaultAsync(int dailyLimit, CancellationToken cancellationToken = default);

    Task SetUserLimitAsync(string userId, int dailyLimit, CancellationToken cancellationToken = default);

    Task RemoveUserLimitAsync(string userId, CancellationToken cancellationToken = default);
}