using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

public sealed class ServerComplaintGateway : IComplaintGateway
{
    private readonly ComplaintService _complaintService;
    private readonly AuthenticationStateProvider _authenticationStateProvider;

    public ServerComplaintGateway(
        ComplaintService complaintService,
        AuthenticationStateProvider authenticationStateProvider)
    {
        _complaintService = complaintService;
        _authenticationStateProvider = authenticationStateProvider;
    }

    public async Task<ComplaintListResponse> GetComplaintsAsync(
        ComplaintStatus? status,
        int page)
    {
        return await _complaintService.GetComplaintsAsync(
            await GetUserAsync(), status, page);
    }

    public async Task<ComplaintDetails> GetComplaintAsync(int id)
    {
        return await _complaintService.GetComplaintAsync(
                await GetUserAsync(), id)
            ?? throw new KeyNotFoundException();
    }

    public async Task<List<ConversationRecipient>> GetRecipientsAsync()
    {
        return await _complaintService.GetRecipientsAsync(
            await GetUserAsync());
    }

    public async Task<ComplaintDetails> SubmitComplaintAsync(
        SubmitComplaintRequest request)
    {
        return await _complaintService.SubmitComplaintAsync(
            await GetUserAsync(), request);
    }

    public async Task<ComplaintDetails> UpdateStatusAsync(
        int id,
        UpdateComplaintStatusRequest request)
    {
        return await _complaintService.UpdateStatusAsync(
                await GetUserAsync(), id, request)
            ?? throw new KeyNotFoundException();
    }

    private async Task<ClaimsPrincipal> GetUserAsync()
    {
        var state = await _authenticationStateProvider
            .GetAuthenticationStateAsync();

        return state.User;
    }
}