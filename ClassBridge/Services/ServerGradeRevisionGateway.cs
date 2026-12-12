using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

public sealed class ServerGradeRevisionGateway : IGradeRevisionGateway
{
    private readonly GradeRevisionService _service;
    private readonly AuthenticationStateProvider _auth;

    public ServerGradeRevisionGateway(GradeRevisionService service, AuthenticationStateProvider auth)
    {
        _service = service;
        _auth = auth;
    }

    public async Task<List<GradeRevisionItem>> GetAsync(string type, int recordId) =>
        await _service.GetAsync((await _auth.GetAuthenticationStateAsync()).User, type, recordId);

    public async Task ReviseAsync(string type, int recordId, ReviseGradeRequest request) =>
        await _service.ReviseAsync(
            (await _auth.GetAuthenticationStateAsync()).User, type, recordId, request);
}