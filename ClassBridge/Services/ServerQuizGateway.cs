using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

public sealed class ServerQuizGateway : IQuizGateway
{
    private readonly QuizService _quizService;
    private readonly AuthenticationStateProvider _authenticationState;

    public ServerQuizGateway(
        QuizService quizService,
        AuthenticationStateProvider authenticationState)
    {
        _quizService = quizService;
        _authenticationState = authenticationState;
    }

    public async Task<QuizListResponse> GetQuizzesAsync(
        string? search,
        QuizStatus? status,
        int page = 1)
    {
        var state =
            await _authenticationState.GetAuthenticationStateAsync();

        return await _quizService.GetQuizzesAsync(
            state.User,
            search,
            status,
            page);
    }
}