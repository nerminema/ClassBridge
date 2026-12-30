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
    private readonly GroupJoinService _joinService;
    private readonly QuizResultsService _resultsService;
    private readonly AuthenticationStateProvider _authenticationState;

    public ServerGroupGateway(
        GroupService groupService,
        GroupJoinService joinService,
        QuizResultsService resultsService,
        AuthenticationStateProvider authenticationState)
    {
        _groupService = groupService;
        _joinService = joinService;
        _resultsService = resultsService;
        _authenticationState = authenticationState;
    }

    public async Task<PublishQuizResultsResult> PublishQuizResultsAsync(
        int groupId,
        int quizId)
    {
        return await _resultsService.PublishAsync(
                   await GetUserAsync(),
                   groupId,
                   quizId)
               ?? throw new KeyNotFoundException("Quiz not found.");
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

    public async Task<GroupDetails> CopyGroupAsync(int id, CopyGroupRequest request)
    {
        return await _groupService.CopyGroupAsync(
                await GetUserAsync(),
                id,
                request)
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

    public async Task RecordCashAsync(int groupId, string studentUserId, decimal amountEgp)
    {
        if (!await _groupService.RecordCashAsync(await GetUserAsync(), groupId, studentUserId, amountEgp))
        {
            throw new KeyNotFoundException("Student not found.");
        }
    }

    public async Task RemoveCashAsync(int groupId, string studentUserId)
    {
        if (!await _groupService.RemoveCashAsync(await GetUserAsync(), groupId, studentUserId))
        {
            throw new KeyNotFoundException("No cash payment to remove.");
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

    public async Task<List<GroupOption>> GetTransferTargetsAsync(int groupId)
    {
        return await _groupService.GetTransferTargetsAsync(
                   await GetUserAsync(),
                   groupId)
               ?? [];
    }

    public async Task TransferStudentAsync(
        int groupId,
        string studentUserId,
        TransferMemberRequest request)
    {
        if (!await _groupService.TransferStudentAsync(
                await GetUserAsync(),
                groupId,
                studentUserId,
                request))
        {
            throw new KeyNotFoundException("Group not found.");
        }
    }

    public async Task<ClassroomResponse?> GetClassroomAsync(int groupId)
    {
        return await _groupService.GetClassroomAsync(
            await GetUserAsync(),
            groupId);
    }

    public async Task<GroupJoinInfo?> GetJoinInfoAsync(string token)
    {
        return await _joinService.GetJoinInfoAsync(
            await GetUserAsync(),
            token);
    }

    public async Task<GroupJoinResult> JoinAsync(string token)
    {
        return await _joinService.JoinAsync(await GetUserAsync(), token)
            ?? throw new KeyNotFoundException("Group not found.");
    }

    public async Task<GroupJoinResult> RenewAsync(int groupId)
    {
        return await _joinService.RenewAsync(await GetUserAsync(), groupId)
            ?? throw new KeyNotFoundException("Group not found.");
    }

    public async Task<LessonPurchaseResult> BuyLessonAsync(int lessonId)
    {
        return await _joinService.BuyLessonAsync(await GetUserAsync(), lessonId)
            ?? throw new KeyNotFoundException("Lesson not found.");
    }

    public async Task<GroupDetails> RegenerateJoinLinkAsync(int groupId)
    {
        var user = await GetUserAsync();

        if (!await _joinService.RegenerateLinkAsync(user, groupId))
        {
            throw new KeyNotFoundException("Group not found.");
        }

        return await _groupService.GetGroupAsync(user, groupId)
            ?? throw new KeyNotFoundException("Group not found.");
    }

    public async Task<GroupEarnings> GetEarningsAsync(int groupId)
    {
        return await _joinService.GetEarningsAsync(
                await GetUserAsync(),
                groupId)
            ?? throw new KeyNotFoundException("Group not found.");
    }

    private async Task<ClaimsPrincipal> GetUserAsync()
    {
        var state =
            await _authenticationState.GetAuthenticationStateAsync();

        return state.User;
    }
}
