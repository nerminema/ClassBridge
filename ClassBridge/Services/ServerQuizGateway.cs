using System.Security.Claims;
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
        int page = 1,
        int? groupId = null)
    {
        var user = await GetUserAsync();

        return await _quizService.GetQuizzesAsync(
            user,
            search,
            status,
            page,
            groupId);
    }

    public async Task<QuizDetails?> GetQuizAsync(int id)
    {
        var user = await GetUserAsync();

        return await _quizService.GetQuizAsync(user, id);
    }

    public async Task<QuizDetails> CreateQuizAsync(
        SaveQuizRequest request)
    {
        var user = await GetUserAsync();

        return await _quizService.CreateQuizAsync(user, request);
    }

    public async Task<QuizDetails?> UpdateQuizAsync(
        int id,
        SaveQuizRequest request)
    {
        var user = await GetUserAsync();

        return await _quizService.UpdateQuizAsync(user, id, request);
    }

    private async Task<ClaimsPrincipal> GetUserAsync()
    {
        var state =
            await _authenticationState.GetAuthenticationStateAsync();

        return state.User;
    }
}