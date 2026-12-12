using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

public sealed class ServerNotificationDeliveryGateway
    : INotificationDeliveryGateway
{
    private readonly NotificationDeliveryService _deliveryService;
    private readonly AuthenticationStateProvider _authenticationState;

    public ServerNotificationDeliveryGateway(
        NotificationDeliveryService deliveryService,
        AuthenticationStateProvider authenticationState)
    {
        _deliveryService = deliveryService;
        _authenticationState = authenticationState;
    }

    public async Task<NotificationDeliveryListResponse> GetDeliveriesAsync(
        DeliveryStatus? status,
        int page = 1)
    {
        return await _deliveryService.GetDeliveriesAsync(
            await GetUserAsync(),
            status,
            page);
    }

    public async Task<NotificationDeliveryItem> RetryAsync(int id)
    {
        return await _deliveryService.RetryAsync(
                await GetUserAsync(),
                id)
            ?? throw new KeyNotFoundException("Delivery not found.");
    }

    private async Task<ClaimsPrincipal> GetUserAsync()
    {
        var state =
            await _authenticationState.GetAuthenticationStateAsync();

        return state.User;
    }
}