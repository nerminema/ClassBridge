using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

public sealed class ServerQuizAttemptGateway : IQuizAttemptGateway
{
    private readonly QuizAttemptService _attemptService;
    private readonly QuizRemarkService _remarkService;
    private readonly AuthenticationStateProvider _authenticationState;

    public ServerQuizAttemptGateway(
        QuizAttemptService attemptService,
        QuizRemarkService remarkService,
        AuthenticationStateProvider authenticationState)
    {
        _attemptService = attemptService;
        _remarkService = remarkService;
        _authenticationState = authenticationState;
    }

    public async Task<QuizAttemptsResponse?> GetAttemptsAsync(int quizId)
    {
        var state =
            await _authenticationState.GetAuthenticationStateAsync();

        return await _attemptService.GetAttemptsAsync(state.User, quizId);
    }

    public async Task<QuizRemarkResult?> RemarkAsync(int quizId, bool apply)
    {
        var state =
            await _authenticationState.GetAuthenticationStateAsync();

        return await _remarkService.RemarkAsync(state.User, quizId, apply);
    }
}
