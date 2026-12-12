using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

public sealed class ServerQuizAttemptGateway : IQuizAttemptGateway
{
    private readonly QuizAttemptService _attemptService;
    private readonly AuthenticationStateProvider _authenticationState;

    public ServerQuizAttemptGateway(
        QuizAttemptService attemptService,
        AuthenticationStateProvider authenticationState)
    {
        _attemptService = attemptService;
        _authenticationState = authenticationState;
    }

    public async Task<QuizAttemptsResponse?> GetAttemptsAsync(int quizId)
    {
        var state =
            await _authenticationState.GetAuthenticationStateAsync();

        return await _attemptService.GetAttemptsAsync(state.User, quizId);
    }
}