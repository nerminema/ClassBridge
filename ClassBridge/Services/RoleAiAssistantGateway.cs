using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using ClassBridge.Data;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

// One assistant interface, two very different assistants: teachers get the
// full one, students the limited reminder-only one. The role is read from the
// signed-in user every time, never from anything the browser sends.
public sealed class RoleAiAssistantGateway(
    AuthenticationStateProvider authentication,
    ServerAiAssistantGateway teacher,
    ServerStudentAssistantGateway student) : IAiAssistantGateway, IDisposable
{
    private async Task<IAiAssistantGateway> PickAsync()
    {
        var user = (await authentication.GetAuthenticationStateAsync()).User;
        if (user.FindFirstValue(ClaimTypes.NameIdentifier) is null) throw new UnauthorizedAccessException();
        if (user.IsInRole(AppRoles.Teacher)) return teacher;
        if (user.IsInRole(AppRoles.Student)) return student;
        throw new UnauthorizedAccessException();
    }

    public async Task<AiAssistantHome> GetHomeAsync() => await (await PickAsync()).GetHomeAsync();

    public async Task<List<AiChatEntry>> SendAsync(string message, string language, AiShortcut? shortcut = null,
        CancellationToken cancellationToken = default) =>
        await (await PickAsync()).SendAsync(message, language, shortcut, cancellationToken);

    public async Task<List<AiChatEntry>> ResolveActionAsync(string actionId, bool approve, string language,
        CancellationToken cancellationToken = default) =>
        await (await PickAsync()).ResolveActionAsync(actionId, approve, language, cancellationToken);

    public async Task<AiAssistantHome> ResetAsync(bool forgetLearning) =>
        await (await PickAsync()).ResetAsync(forgetLearning);

    public async Task<List<AiShortcut>> GetShortcutsAsync() => await (await PickAsync()).GetShortcutsAsync();

    public async Task<AiAttachment> AttachAsync(string fileName, Stream content,
        CancellationToken cancellationToken = default) =>
        await (await PickAsync()).AttachAsync(fileName, content, cancellationToken);

    public async Task<List<AiAttachment>> RemoveAttachmentAsync(int id) =>
        await (await PickAsync()).RemoveAttachmentAsync(id);

    // Only teachers feed the shortcut suggestions.
    public async Task RecordVisitAsync(string relativePath)
    {
        var user = (await authentication.GetAuthenticationStateAsync()).User;
        if (user.IsInRole(AppRoles.Teacher)) await teacher.RecordVisitAsync(relativePath);
    }

    // The teacher gateway deletes its temporary files when the circuit ends.
    public void Dispose() => teacher.Dispose();
}
