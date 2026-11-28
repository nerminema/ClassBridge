using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

public sealed class ServerLessonGateway : ILessonGateway
{
    private readonly LessonService _lessonService;
    private readonly AuthenticationStateProvider _authenticationState;

    public ServerLessonGateway(
        LessonService lessonService,
        AuthenticationStateProvider authenticationState)
    {
        _lessonService = lessonService;
        _authenticationState = authenticationState;
    }

    public async Task<LessonListResponse> GetLessonsAsync(
        string? search,
        int? groupId,
        int page = 1)
    {
        return await _lessonService.GetLessonsAsync(
            await GetUserAsync(),
            search,
            groupId,
            page);
    }

    public async Task<LessonListItem?> GetLessonAsync(int id)
    {
        return await _lessonService.GetLessonAsync(
            await GetUserAsync(),
            id);
    }

    public async Task<LessonListItem> CreateLessonAsync(
        SaveLessonRequest request)
    {
        return await _lessonService.CreateLessonAsync(
            await GetUserAsync(),
            request);
    }

    public async Task<LessonListItem> UpdateLessonAsync(
        int id,
        SaveLessonRequest request)
    {
        return await _lessonService.UpdateLessonAsync(
                await GetUserAsync(),
                id,
                request)
            ?? throw new KeyNotFoundException("Lesson not found.");
    }

    private async Task<ClaimsPrincipal> GetUserAsync()
    {
        var state =
            await _authenticationState.GetAuthenticationStateAsync();

        return state.User;
    }
}