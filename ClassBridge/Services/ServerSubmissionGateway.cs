using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

public sealed class ServerSubmissionGateway : ISubmissionGateway
{
    private readonly SubmissionService _submissionService;
    private readonly AuthenticationStateProvider _authenticationState;

    public ServerSubmissionGateway(
        SubmissionService submissionService,
        AuthenticationStateProvider authenticationState)
    {
        _submissionService = submissionService;
        _authenticationState = authenticationState;
    }

    public async Task<AssignmentSubmissionsResponse?> GetSubmissionsAsync(
        int assignmentId)
    {
        var user = await GetUserAsync();

        return await _submissionService.GetSubmissionsAsync(
            user,
            assignmentId);
    }

    public async Task<SubmissionDetails?> GetSubmissionAsync(
        int assignmentId,
        int studentId)
    {
        var user = await GetUserAsync();

        return await _submissionService.GetSubmissionAsync(
            user,
            assignmentId,
            studentId);
    }

    public async Task<SubmissionDetails?> GradeSubmissionAsync(
        int assignmentId,
        int studentId,
        GradeSubmissionRequest request)
    {
        var user = await GetUserAsync();

        return await _submissionService.GradeSubmissionAsync(
            user,
            assignmentId,
            studentId,
            request);
    }

    private async Task<ClaimsPrincipal> GetUserAsync()
    {
        var state =
            await _authenticationState.GetAuthenticationStateAsync();

        return state.User;
    }
}