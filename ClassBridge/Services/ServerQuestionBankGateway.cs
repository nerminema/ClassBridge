using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

public sealed class ServerQuestionBankGateway : IQuestionBankGateway
{
    private readonly QuestionBankService _bankService;
    private readonly AuthenticationStateProvider _authenticationState;

    public ServerQuestionBankGateway(
        QuestionBankService bankService,
        AuthenticationStateProvider authenticationState)
    {
        _bankService = bankService;
        _authenticationState = authenticationState;
    }

    public async Task<QuestionBankResponse?> GetBankAsync(
        int lessonId,
        QuestionType? type = null)
    {
        var user = await GetUserAsync();

        return await _bankService.GetBankAsync(user, lessonId, type);
    }

    public async Task<BankItemDetails?> GetItemAsync(
        int lessonId,
        int itemId)
    {
        var user = await GetUserAsync();

        return await _bankService.GetItemAsync(user, lessonId, itemId);
    }

    public async Task<BankItemDetails?> CreateItemAsync(
        int lessonId,
        SaveQuestionRequest request)
    {
        var user = await GetUserAsync();

        return await _bankService.CreateItemAsync(user, lessonId, request);
    }

    public async Task<BankItemDetails?> UpdateItemAsync(
        int lessonId,
        int itemId,
        SaveQuestionRequest request)
    {
        var user = await GetUserAsync();

        return await _bankService.UpdateItemAsync(
            user,
            lessonId,
            itemId,
            request);
    }

    public async Task<bool> DeleteItemAsync(int lessonId, int itemId)
    {
        var user = await GetUserAsync();

        return await _bankService.DeleteItemAsync(user, lessonId, itemId);
    }

    private async Task<ClaimsPrincipal> GetUserAsync()
    {
        var state =
            await _authenticationState.GetAuthenticationStateAsync();

        return state.User;
    }
}