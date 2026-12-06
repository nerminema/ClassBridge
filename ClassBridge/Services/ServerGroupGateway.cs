using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

// Used while a page is prerendered or runs on the server: calls the
// service directly with the signed-in user, like the HTTP gateway would.
public sealed class ServerGroupGateway : IGroupGateway
{
    private readonly GroupService _groupService;
    private readonly AuthenticationStateProvider _authenticationState;

    public ServerGroupGateway(
        GroupService groupService,
        AuthenticationStateProvider authenticationState)
    {
        _groupService = groupService;
        _authenticationState = authenticationState;
    }

    public async Task<List<GroupCard>> GetMyGroupsAsync()
    {
        return await _groupService.GetMyGroupsAsync(await GetUserAsync());
    }

    public async Task<List<GroupOption>> GetOptionsAsync()
    {
        return await _groupService.GetOptionsAsync(await GetUserAsync());
    }

    public async Task<GroupDetails> CreateGroupAsync(SaveGroupRequest request)
    {
        return await _groupService.CreateGroupAsync(
            await GetUserAsync(),
            request);
    }

    public async Task<GroupDetails?> GetGroupAsync(int id)
    {
        return await _groupService.GetGroupAsync(await GetUserAsync(), id);
    }

    public async Task<GroupDetails> UpdateGroupAsync(
        int id,
        SaveGroupRequest request)
    {
        return await _groupService.UpdateGroupAsync(
                await GetUserAsync(),
                id,
                request)
            ?? throw new KeyNotFoundException("Group not found.");
    }

    public async Task<GroupDetails> SetArchivedAsync(int id, bool archived)
    {
        return await _groupService.SetArchivedAsync(
                await GetUserAsync(),
                id,
                archived)
            ?? throw new KeyNotFoundException("Group not found.");
    }

    public async Task<List<GroupMemberItem>> GetMembersAsync(
        int groupId,
        string? filter,
        string? search)
    {
        return await _groupService.GetMembersAsync(
                await GetUserAsync(),
                groupId,
                filter,
                search)
            ?? throw new KeyNotFoundException("Group not found.");
    }

    public async Task<List<GroupCandidate>> GetCandidatesAsync(int groupId)
    {
        return await _groupService.GetCandidatesAsync(
                await GetUserAsync(),
                groupId)
            ?? throw new KeyNotFoundException("Group not found.");
    }

    public async Task AddMemberAsync(
        int groupId,
        AddGroupMemberRequest request)
    {
        if (!await _groupService.AddMemberAsync(
                await GetUserAsync(),
                groupId,
                request))
        {
            throw new KeyNotFoundException("Group not found.");
        }
    }

    public async Task ApplyActionAsync(
        int groupId,
        string userId,
        GroupMemberAction action)
    {
        if (!await _groupService.ApplyActionAsync(
                await GetUserAsync(),
                groupId,
                userId,
                action))
        {
            throw new ValidationException(
                "That action is not allowed for this member.");
        }
    }

    public async Task<ClassroomResponse?> GetClassroomAsync(int groupId)
    {
        return await _groupService.GetClassroomAsync(
            await GetUserAsync(),
            groupId);
    }

    private async Task<ClaimsPrincipal> GetUserAsync()
    {
        var state =
            await _authenticationState.GetAuthenticationStateAsync();

        return state.User;
    }
}
