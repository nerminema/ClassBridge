using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

public sealed class ServerAnnouncementGateway : IAnnouncementGateway
{
    private readonly AnnouncementService _announcementService;
    private readonly AuthenticationStateProvider _authenticationState;

    public ServerAnnouncementGateway(
        AnnouncementService announcementService,
        AuthenticationStateProvider authenticationState)
    {
        _announcementService = announcementService;
        _authenticationState = authenticationState;
    }

    public async Task<AnnouncementListResponse> GetAnnouncementsAsync(
        string? search,
        int? groupId,
        AnnouncementStatusFilter status,
        int page = 1)
    {
        return await _announcementService.GetAnnouncementsAsync(
            await GetUserAsync(),
            search,
            groupId,
            status,
            page);
    }

    public async Task<AnnouncementItem?> GetAnnouncementAsync(int id)
    {
        return await _announcementService.GetAnnouncementAsync(
            await GetUserAsync(),
            id);
    }

    public async Task<AnnouncementItem> CreateAnnouncementAsync(
        SaveAnnouncementRequest request)
    {
        return await _announcementService.CreateAnnouncementAsync(
            await GetUserAsync(),
            request);
    }

    public async Task<AnnouncementItem> UpdateAnnouncementAsync(
        int id,
        SaveAnnouncementRequest request)
    {
        return await _announcementService.UpdateAnnouncementAsync(
                await GetUserAsync(),
                id,
                request)
            ?? throw new KeyNotFoundException("Announcement not found.");
    }

    public async Task<AnnouncementItem> SetPublishedAsync(
        int id,
        bool isPublished)
    {
        return await _announcementService.SetPublishedAsync(
                await GetUserAsync(),
                id,
                isPublished)
            ?? throw new KeyNotFoundException("Announcement not found.");
    }

    public async Task DeleteAnnouncementAsync(int id)
    {
        var deleted = await _announcementService.ArchiveAnnouncementAsync(
            await GetUserAsync(),
            id);

        if (!deleted)
        {
            throw new KeyNotFoundException("Announcement not found.");
        }
    }

    private async Task<ClaimsPrincipal> GetUserAsync()
    {
        var state =
            await _authenticationState.GetAuthenticationStateAsync();

        return state.User;
    }
}