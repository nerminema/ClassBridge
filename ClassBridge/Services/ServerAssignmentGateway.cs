using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

public sealed class ServerAssignmentGateway : IAssignmentGateway
{
    private readonly AssignmentService _assignmentService;
    private readonly AuthenticationStateProvider _authenticationState;

    public ServerAssignmentGateway(
        AssignmentService assignmentService,
        AuthenticationStateProvider authenticationState)
    {
        _assignmentService = assignmentService;
        _authenticationState = authenticationState;
    }

    public async Task<AssignmentListResponse> GetAssignmentsAsync(
        string? search,
        int page = 1,
        int? groupId = null)
    {
        var user = await GetUserAsync();

        return await _assignmentService.GetAssignmentsAsync(
            user,
            search,
            page,
            groupId);
    }

    public async Task<AssignmentDetails?> GetAssignmentAsync(int id)
    {
        var user = await GetUserAsync();

        return await _assignmentService.GetAssignmentAsync(user, id);
    }

    public async Task<AssignmentDetails> CreateAssignmentAsync(
        SaveAssignmentRequest request)
    {
        var user = await GetUserAsync();

        return await _assignmentService.CreateAssignmentAsync(
            user,
            request);
    }

    public async Task<AssignmentDetails?> UpdateAssignmentAsync(
        int id,
        SaveAssignmentRequest request)
    {
        var user = await GetUserAsync();

        return await _assignmentService.UpdateAssignmentAsync(
            user,
            id,
            request);
    }

    private async Task<ClaimsPrincipal> GetUserAsync()
    {
        var state =
            await _authenticationState.GetAuthenticationStateAsync();

        return state.User;
    }
}