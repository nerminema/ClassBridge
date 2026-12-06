using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

public sealed class ServerGradebookGateway : IGradebookGateway
{
    private readonly GradebookService _service;
    private readonly AuthenticationStateProvider _auth;

    public ServerGradebookGateway(GradebookService service, AuthenticationStateProvider auth)
    {
        _service = service;
        _auth = auth;
    }

    public async Task<List<GradebookRow>> GetAsync(int? groupId = null) =>
        await _service.GetAsync(
            (await _auth.GetAuthenticationStateAsync()).User,
            groupId);
}