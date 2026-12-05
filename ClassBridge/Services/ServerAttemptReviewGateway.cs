using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

public sealed class ServerAttemptReviewGateway : IAttemptReviewGateway
{
    private readonly AttemptReviewService _service;
    private readonly AuthenticationStateProvider _auth;

    public ServerAttemptReviewGateway(AttemptReviewService service, AuthenticationStateProvider auth)
    {
        _service = service;
        _auth = auth;
    }

    public async Task<AttemptReviewDetails?> GetAsync(int attemptId) =>
        await _service.GetAsync((await _auth.GetAuthenticationStateAsync()).User, attemptId);

    public async Task<AttemptReviewDetails?> SaveAsync(int attemptId, SaveMarksRequest request) =>
        await _service.SaveAsync((await _auth.GetAuthenticationStateAsync()).User, attemptId, request);
}