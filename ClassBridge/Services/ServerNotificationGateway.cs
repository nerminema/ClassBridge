using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

public sealed class ServerNotificationGateway : INotificationGateway
{
    private readonly NotificationService _notificationService;
    private readonly AuthenticationStateProvider _authenticationState;

    public ServerNotificationGateway(
        NotificationService notificationService,
        AuthenticationStateProvider authenticationState)
    {
        _notificationService = notificationService;
        _authenticationState = authenticationState;
    }

    public async Task<NotificationListResponse> GetNotificationsAsync(
        NotificationFilter filter,
        int page = 1)
    {
        return await _notificationService.GetNotificationsAsync(
            await GetUserAsync(),
            filter,
            page);
    }

    public async Task<int> GetUnreadCountAsync()
    {
        return await _notificationService.GetUnreadCountAsync(
            await GetUserAsync());
    }

    public async Task MarkAsReadAsync(int id)
    {
        var found = await _notificationService.MarkAsReadAsync(
            await GetUserAsync(),
            id);

        if (!found)
        {
            throw new KeyNotFoundException("Notification not found.");
        }
    }

    public async Task DeleteAsync(int id)
    {
        if (!await _notificationService.DeleteAsync(await GetUserAsync(), id))
        {
            throw new KeyNotFoundException("Notification not found.");
        }
    }

    public async Task<int> MarkAllAsReadAsync()
    {
        return await _notificationService.MarkAllAsReadAsync(
            await GetUserAsync());
    }

    private async Task<ClaimsPrincipal> GetUserAsync()
    {
        var state =
            await _authenticationState.GetAuthenticationStateAsync();

        return state.User;
    }
}