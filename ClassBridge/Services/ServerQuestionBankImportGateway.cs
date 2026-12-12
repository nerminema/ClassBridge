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

    public async Task<BankImportPreview?> PreviewAsync(
        int lessonId,
        string csv)
    {
        var user = await GetUserAsync();

        return await _importService.PreviewAsync(user, lessonId, csv);
    }

    public async Task<BankImportResult?> ImportAsync(
        int lessonId,
        string csv)
    {
        var user = await GetUserAsync();

        return await _importService.ImportAsync(user, lessonId, csv);
    }

    private async Task<ClaimsPrincipal> GetUserAsync()
    {
        var state =
            await _authenticationState.GetAuthenticationStateAsync();

        return state.User;
    }
}