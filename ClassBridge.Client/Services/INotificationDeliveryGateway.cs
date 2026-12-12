using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface INotificationDeliveryGateway
{
    Task<NotificationDeliveryListResponse> GetDeliveriesAsync(
        DeliveryStatus? status,
        int page = 1);

    Task<NotificationDeliveryItem> RetryAsync(int id);
}