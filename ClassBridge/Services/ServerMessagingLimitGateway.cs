using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

public class ServerMessagingLimitGateway : IMessagingLimitGateway
{
    private readonly AuthenticationStateProvider _authentication;
    private readonly MessagingLimitService _limits;

    public ServerMessagingLimitGateway(
        AuthenticationStateProvider authentication,
        MessagingLimitService limits)
    {
        _authentication = authentication;
        _limits = limits;
    }

    private async Task<System.Security.Claims.ClaimsPrincipal> UserAsync() =>
        (await _authentication.GetAuthenticationStateAsync()).User;

    public async Task<MessagingLimitSettings> GetSettingsAsync(
        CancellationToken cancellationToken = default) =>
        await _limits.GetSettingsAsync(await UserAsync(), cancellationToken);

    public async Task SetDefaultAsync(int dailyLimit, CancellationToken cancellationToken = default) =>
        await _limits.SetDefaultAsync(await UserAsync(), dailyLimit, cancellationToken);

    public async Task SetUserLimitAsync(
        string userId, int dailyLimit, CancellationToken cancellationToken = default) =>
        await _limits.SetUserLimitAsync(await UserAsync(), userId, dailyLimit, cancellationToken);

    public async Task RemoveUserLimitAsync(
        string userId, CancellationToken cancellationToken = default) =>
        await _limits.RemoveUserLimitAsync(await UserAsync(), userId, cancellationToken);
}