using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

public sealed class ServerMaterialGateway : IMaterialGateway
{
    private readonly MaterialService _materialService;
    private readonly AuthenticationStateProvider _authenticationState;

    public ServerMaterialGateway(
        MaterialService materialService,
        AuthenticationStateProvider authenticationState)
    {
        _materialService = materialService;
        _authenticationState = authenticationState;
    }

    public async Task<List<MaterialListItem>> GetMaterialsAsync(int lessonId)
    {
        return await _materialService.GetMaterialsAsync(
                await GetUserAsync(),
                lessonId)
            ?? throw new KeyNotFoundException("Lesson not found.");
    }

    public async Task<MaterialListItem> UploadMaterialAsync(
        int lessonId,
        string? title,
        string fileName,
        Stream content)
    {
        return await _materialService.UploadAsync(
                await GetUserAsync(),
                lessonId,
                title,
                fileName,
                content)
            ?? throw new KeyNotFoundException("Lesson not found.");
    }

    public async Task<MaterialListItem> UpdateMaterialAsync(
        int id,
        UpdateMaterialRequest request)
    {
        return await _materialService.UpdateMaterialAsync(
                await GetUserAsync(),
                id,
                request)
            ?? throw new KeyNotFoundException("Material not found.");
    }

    public async Task DeleteMaterialAsync(int id)
    {
        var deleted = await _materialService.DeleteMaterialAsync(
            await GetUserAsync(),
            id);

        if (!deleted)
        {
            throw new KeyNotFoundException("Material not found.");
        }
    }

    private async Task<ClaimsPrincipal> GetUserAsync()
    {
        var state =
            await _authenticationState.GetAuthenticationStateAsync();

        return state.User;
    }
}