using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

public sealed class ServerNotificationPreferenceGateway
    : INotificationPreferenceGateway
{
    private readonly NotificationPreferenceService _preferenceService;
    private readonly AuthenticationStateProvider _authenticationState;

    public ServerNotificationPreferenceGateway(
        NotificationPreferenceService preferenceService,
        AuthenticationStateProvider authenticationState)
    {
        _preferenceService = preferenceService;
        _authenticationState = authenticationState;
    }

    public async Task<List<NotificationPreferenceItem>> GetPreferencesAsync()
    {
        return await _preferenceService.GetPreferencesAsync(
            await GetUserAsync());
    }

    public async Task<List<NotificationPreferenceItem>> SavePreferencesAsync(
        SaveNotificationPreferencesRequest request)
    {
        return await _preferenceService.SavePreferencesAsync(
            await GetUserAsync(),
            request);
    }

    private async Task<ClaimsPrincipal> GetUserAsync()
    {
        var state =
            await _authenticationState.GetAuthenticationStateAsync();

        return state.User;
    }
}