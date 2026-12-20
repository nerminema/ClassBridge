using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services.Ebooks;

public sealed class ServerEbookGateway(
    EbookService service,
    AuthenticationStateProvider authentication) : IEbookGateway
{
    private async Task<System.Security.Claims.ClaimsPrincipal> UserAsync() =>
        (await authentication.GetAuthenticationStateAsync()).User;

    public async Task<int> CreateAsync(int materialId) =>
        await service.CreateAsync(await UserAsync(), materialId);

    public async Task<EbookEditorView?> GetEditorAsync(int ebookId) =>
        await service.GetEditorAsync(await UserAsync(), ebookId);

    public async Task<int> SaveFieldAsync(int ebookId, EbookFieldSave field) =>
        await service.SaveFieldAsync(await UserAsync(), ebookId, field);

    public async Task<bool> DeleteFieldAsync(int ebookId, int fieldId) =>
        await service.DeleteFieldAsync(await UserAsync(), ebookId, fieldId);

    public async Task SetPublishedAsync(int ebookId, bool published) =>
        await service.SetPublishedAsync(await UserAsync(), ebookId, published);

    public async Task ReprocessAsync(int ebookId) =>
        await service.ReprocessAsync(await UserAsync(), ebookId);

    public async Task DeleteAsync(int ebookId) =>
        await service.DeleteAsync(await UserAsync(), ebookId);

    public async Task<List<EbookAttemptRow>> GetAttemptsAsync(int ebookId) =>
        await service.GetAttemptsAsync(await UserAsync(), ebookId);

    public async Task<int> RecheckAsync(int ebookId, int? attemptId) =>
        await service.RecheckAsync(await UserAsync(), ebookId, attemptId);

    public async Task<EbookAttemptMarking?> GetMarkingAsync(int attemptId) =>
        await service.GetMarkingAsync(await UserAsync(), attemptId);

    public async Task SaveMarksAsync(int attemptId, List<EbookMarkSave> marks) =>
        await service.SaveMarksAsync(await UserAsync(), attemptId, marks);

    public async Task<List<EbookOption>> GetOptionsAsync() =>
        await service.GetOptionsAsync(await UserAsync());

    public async Task<int> CreateHomeworkAsync(int ebookId, EbookHomeworkRequest request) =>
        await service.CreateHomeworkAsync(await UserAsync(), ebookId, request);

    public async Task<EbookStudentView?> GetForStudentAsync(int ebookId, int? homeworkId = null) =>
        await service.GetForStudentAsync(await UserAsync(), ebookId, homeworkId);

    public async Task<EbookStudentView?> NewAttemptAsync(int ebookId) =>
        await service.NewAttemptAsync(await UserAsync(), ebookId);

    public async Task SaveAnswersAsync(int attemptId, Dictionary<int, string> answers) =>
        await service.SaveAnswersAsync(await UserAsync(), attemptId, answers);

    public async Task<EbookAnswerFile> UploadAnswerFileAsync(
        int attemptId, int fieldId, string fileName, Stream content) =>
        await service.UploadAnswerFileAsync(await UserAsync(), attemptId, fieldId, fileName, content);

    public async Task RemoveAnswerFileAsync(int attemptId, int fieldId) =>
        await service.RemoveAnswerFileAsync(await UserAsync(), attemptId, fieldId);

    public async Task<EbookStudentView?> SubmitAsync(int attemptId, Dictionary<int, string> answers) =>
        await service.SubmitAsync(await UserAsync(), attemptId, answers);
}
