using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

public sealed class ServerQuizPublishGateway : IQuizPublishGateway
{
    private readonly QuizPublishService _service;
    private readonly AuthenticationStateProvider _authenticationState;

    public ServerQuizPublishGateway(
        QuizPublishService service,
        AuthenticationStateProvider authenticationState)
    {
        _service = service;
        _authenticationState = authenticationState;
    }

    public async Task<QuizPreview?> GetPreviewAsync(int id)
    {
        var state = await _authenticationState.GetAuthenticationStateAsync();

        return await _service.GetPreviewAsync(state.User, id);
    }

    public async Task<QuizPreview?> SetPublishedAsync(int id, bool publish)
    {
        var state = await _authenticationState.GetAuthenticationStateAsync();

        return await _service.SetPublishedAsync(state.User, id, publish);
    }
}