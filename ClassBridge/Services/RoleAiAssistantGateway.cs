using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using ClassBridge.Data;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Services;

// One assistant interface, two very different assistants: teachers get the
// full one, students the limited reminder-only one. The role is read from the
// signed-in user every time, never from anything the browser sends. An admin can
// switch the assistant off for everyone but admins; that is enforced here.
public sealed class RoleAiAssistantGateway(
    AuthenticationStateProvider authentication,
    IDbContextFactory<ApplicationDbContext> contextFactory,
    ServerAiAssistantGateway teacher,
    ServerStudentAssistantGateway student) : IAiAssistantGateway, IDisposable
{
    private async Task<ClaimsPrincipal> UserAsync() => (await authentication.GetAuthenticationStateAsync()).User;

    private async Task<IAiAssistantGateway> PickAsync()
    {
        var user = await UserAsync();
        if (user.FindFirstValue(ClaimTypes.NameIdentifier) is null) throw new UnauthorizedAccessException();
        if (user.IsInRole(AppRoles.Teacher)) return teacher;
        if (user.IsInRole(AppRoles.Student)) return student;
        throw new UnauthorizedAccessException();
    }

    // Read every time, so the switch applies to chats that are already open.
    public async Task<bool> IsUnderMaintenanceAsync()
    {
        if ((await UserAsync()).IsInRole(AppRoles.Admin)) return false;
        await using var db = await contextFactory.CreateDbContextAsync();
        return await db.PlatformSettings.AnyAsync(s => s.Id == 1 && s.AiAssistantDisabled);
    }

    // For anything that runs the assistant.
    private async Task<IAiAssistantGateway> RunningAsync()
    {
        var assistant = await PickAsync();
        if (await IsUnderMaintenanceAsync()) throw new AiMaintenanceException();
        return assistant;
    }

    private static AiAssistantHome Maintenance() => new() { UnderMaintenance = true };

    public async Task<AiAssistantHome> GetHomeAsync()
    {
        var assistant = await PickAsync();
        return await IsUnderMaintenanceAsync() ? Maintenance() : await assistant.GetHomeAsync();
    }

    public async Task<List<AiChatEntry>> SendAsync(string message, string language, AiShortcut? shortcut = null,
        CancellationToken cancellationToken = default) =>
        await (await RunningAsync()).SendAsync(message, language, shortcut, cancellationToken);

    public async Task<List<AiChatEntry>> ResolveActionAsync(string actionId, bool approve, string language,
        CancellationToken cancellationToken = default) =>
        await (await RunningAsync()).ResolveActionAsync(actionId, approve, language, cancellationToken);

    public async Task<AiAssistantHome> ResetAsync(bool forgetLearning)
    {
        var assistant = await PickAsync();
        return await IsUnderMaintenanceAsync() ? Maintenance() : await assistant.ResetAsync(forgetLearning);
    }

    public async Task<List<AiShortcut>> GetShortcutsAsync() => await (await PickAsync()).GetShortcutsAsync();

    public async Task<AiAttachment> AttachAsync(string fileName, Stream content,
        CancellationToken cancellationToken = default) =>
        await (await RunningAsync()).AttachAsync(fileName, content, cancellationToken);

    public async Task<List<AiAttachment>> RemoveAttachmentAsync(int id) =>
        await (await PickAsync()).RemoveAttachmentAsync(id);

    // Only teachers feed the shortcut suggestions.
    public async Task RecordVisitAsync(string relativePath)
    {
        var user = await UserAsync();
        if (user.IsInRole(AppRoles.Teacher)) await teacher.RecordVisitAsync(relativePath);
    }

    // The teacher gateway deletes its temporary files when the circuit ends.
    public void Dispose() => teacher.Dispose();
}
