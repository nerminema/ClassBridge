using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

public sealed class ServerSessionGateway : ISessionGateway
{
    private readonly SessionService _sessionService;
    private readonly AuthenticationStateProvider _authenticationState;

    public ServerSessionGateway(
        SessionService sessionService,
        AuthenticationStateProvider authenticationState)
    {
        _sessionService = sessionService;
        _authenticationState = authenticationState;
    }

    public async Task<List<SessionItem>> GetSessionsAsync(
        DateTime fromUtc,
        DateTime toUtc,
        int? groupId = null)
    {
        return await _sessionService.GetSessionsAsync(
            await GetUserAsync(),
            fromUtc,
            toUtc,
            groupId);
    }

    public async Task<SessionItem?> GetSessionAsync(int id)
    {
        return await _sessionService.GetSessionAsync(
            await GetUserAsync(),
            id);
    }

    public async Task<SessionItem> CreateSessionAsync(
        SaveSessionRequest request)
    {
        return await _sessionService.CreateSessionAsync(
            await GetUserAsync(),
            request);
    }

    public async Task<SessionItem> UpdateSessionAsync(
        int id,
        SaveSessionRequest request)
    {
        return await _sessionService.UpdateSessionAsync(
                await GetUserAsync(),
                id,
                request)
            ?? throw new KeyNotFoundException("Session not found.");
    }

    public async Task<SessionItem> CancelSessionAsync(
        int id,
        CancelSessionRequest request)
    {
        return await _sessionService.CancelSessionAsync(
                await GetUserAsync(),
                id,
                request)
            ?? throw new KeyNotFoundException("Session not found.");
    }

    private async Task<ClaimsPrincipal> GetUserAsync()
    {
        var state =
            await _authenticationState.GetAuthenticationStateAsync();

        return state.User;
    }
}