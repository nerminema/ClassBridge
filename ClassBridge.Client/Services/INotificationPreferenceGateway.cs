using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface INotificationPreferenceGateway
{
    Task<List<NotificationPreferenceItem>> GetPreferencesAsync();

    Task<List<NotificationPreferenceItem>> SavePreferencesAsync(
        SaveNotificationPreferencesRequest request);
}