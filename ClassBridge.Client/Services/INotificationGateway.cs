using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface INotificationGateway
{
    Task<NotificationListResponse> GetNotificationsAsync(
        NotificationFilter filter,
        int page = 1);

    Task<int> GetUnreadCountAsync();

    Task MarkAsReadAsync(int id);

    // Removes one of the user's own notifications.
    Task DeleteAsync(int id);

    // Returns how many notifications were marked as read.
    Task<int> MarkAllAsReadAsync();
}