using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface INotificationGateway
{
    Task<NotificationListResponse> GetNotificationsAsync(
        NotificationFilter filter,
        int page = 1);

    Task<int> GetUnreadCountAsync();

    Task MarkAsReadAsync(int id);

    // Returns how many notifications were marked as read.
    Task<int> MarkAllAsReadAsync();
}