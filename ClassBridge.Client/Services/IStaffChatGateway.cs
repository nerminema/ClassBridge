using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

// Server only. The group chat of a teacher and their assistants.
public interface IStaffChatGateway
{
    // The chats of the signed-in teacher or assistant (created the first time). Empty for everyone else.
    Task<List<StaffChatSummary>> GetChatsAsync();

    // Opening a chat marks it as read.
    Task<StaffChatDetails> GetChatAsync(int id);

    Task<ConversationMessageItem> SendAsync(int id, SendMessageRequest request);

    // The teacher only.
    Task RenameAsync(int id, string name);
}
