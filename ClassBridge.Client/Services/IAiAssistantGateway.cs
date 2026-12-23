using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

// Server only: the model key and the teacher's tools never reach the browser.
public interface IAiAssistantGateway
{
    Task<AiAssistantHome> GetHomeAsync();

    // Whether an admin has switched the assistant off for this user. Answered by
    // the role gateway, which is the one registered.
    Task<bool> IsUnderMaintenanceAsync() => Task.FromResult(false);

    // Returns the whole conversation so far.
    Task<List<AiChatEntry>> SendAsync(string message, string language, AiShortcut? shortcut = null,
        CancellationToken cancellationToken = default);

    Task<List<AiChatEntry>> ResolveActionAsync(string actionId, bool approve, string language,
        CancellationToken cancellationToken = default);

    // Starts a new conversation; forgetLearning also clears style and memory.
    Task<AiAssistantHome> ResetAsync(bool forgetLearning);

    Task<List<AiShortcut>> GetShortcutsAsync();

    // Keeps a file for the assistant to use (teachers only). The caller disposes the stream.
    Task<AiAttachment> AttachAsync(string fileName, Stream content, CancellationToken cancellationToken = default);

    Task<List<AiAttachment>> RemoveAttachmentAsync(int id);

    // A teacher opened a portal page; feeds the shortcut suggestions.
    Task RecordVisitAsync(string relativePath);
}
