namespace ClassBridge.Client.Services;

// Server-only (like IEbookGateway): every page runs in InteractiveServer.
public interface IStudentWarningGateway
{
    // Returns a message saying who received the warning.
    Task<string> WarnAsync(int studentId, string reason);
}
