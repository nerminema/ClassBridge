using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

public sealed class ServerGradePublishGateway : IGradePublishGateway
{
    private readonly GradePublishService _service;
    private readonly AuthenticationStateProvider _auth;

    public ServerGradePublishGateway(GradePublishService service, AuthenticationStateProvider auth)
    {
        _service = service;
        _auth = auth;
    }

    public async Task PublishAsync(PublishGradesRequest request) =>
        await _service.PublishAsync((await _auth.GetAuthenticationStateAsync()).User, request);
}