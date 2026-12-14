using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

public sealed class ServerQuestionBankImportGateway
    : IQuestionBankImportGateway
{
    private readonly QuestionBankImportService _importService;
    private readonly AuthenticationStateProvider _authenticationState;

    public ServerQuestionBankImportGateway(
        QuestionBankImportService importService,
        AuthenticationStateProvider authenticationState)
    {
        _importService = importService;
        _authenticationState = authenticationState;
    }

    public async Task<BankImportRequest?> ReadFileAsync(
        int lessonId,
        BankFileRequest file)
    {
        var user = await GetUserAsync();

        return await _importService.ReadFileAsync(user, lessonId, file);
    }

    public async Task<BankImportPreview?> PreviewAsync(
        int lessonId,
        BankImportRequest request)
    {
        var user = await GetUserAsync();

        return await _importService.PreviewAsync(user, lessonId, request);
    }

    public async Task<BankImportResult?> ImportAsync(
        int lessonId,
        BankImportRequest request)
    {
        var user = await GetUserAsync();

        return await _importService.ImportAsync(user, lessonId, request);
    }

    private async Task<ClaimsPrincipal> GetUserAsync()
    {
        var state =
            await _authenticationState.GetAuthenticationStateAsync();

        return state.User;
    }
}