using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

public sealed class ServerConversationGateway : IConversationGateway
{
    private readonly ConversationService _conversationService;
    private readonly AuthenticationStateProvider _authenticationStateProvider;

    public ServerConversationGateway(
        ConversationService conversationService,
        AuthenticationStateProvider authenticationStateProvider)
    {
        _conversationService = conversationService;
        _authenticationStateProvider = authenticationStateProvider;
    }

    public async Task<ConversationListResponse> GetConversationsAsync()
    {
        return await _conversationService.GetConversationsAsync(
            await GetUserAsync());
    }

    public async Task<ConversationDetails> GetConversationAsync(int id)
    {
        return await _conversationService.GetConversationAsync(
                await GetUserAsync(), id)
            ?? throw new KeyNotFoundException();
    }

    public async Task<List<ConversationRecipient>> GetRecipientsAsync()
    {
        return await _conversationService.GetRecipientsAsync(
            await GetUserAsync());
    }

    public async Task<ConversationDetails> StartConversationAsync(
        StartConversationRequest request)
    {
        return await _conversationService.StartConversationAsync(
            await GetUserAsync(), request);
    }

    public async Task<List<FamilyStaffGroup>> GetFamilyStaffAsync()
    {
        return await _conversationService.GetFamilyStaffAsync(
            await GetUserAsync());
    }

    public async Task<ConversationDetails> MessageStaffAsync(
        StartConversationRequest request)
    {
        return await _conversationService.MessageStaffAsync(
            await GetUserAsync(), request);
    }

    public async Task<ConversationMessageItem> SendMessageAsync(
        int conversationId,
        SendMessageRequest request)
    {
        return await _conversationService.SendMessageAsync(
                await GetUserAsync(), conversationId, request)
            ?? throw new KeyNotFoundException();
    }

    private async Task<ClaimsPrincipal> GetUserAsync()
    {
        var state = await _authenticationStateProvider
            .GetAuthenticationStateAsync();

        return state.User;
    }
}