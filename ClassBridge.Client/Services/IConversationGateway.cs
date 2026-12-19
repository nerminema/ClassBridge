using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IConversationGateway
{
    Task<ConversationListResponse> GetConversationsAsync();

    // Throws KeyNotFoundException when the conversation does not exist.
    Task<ConversationDetails> GetConversationAsync(int id);

    Task<List<ConversationRecipient>> GetRecipientsAsync();

    Task<ConversationDetails> StartConversationAsync(
        StartConversationRequest request);

    // Parents: the teachers and assistants of their children's groups.
    Task<List<FamilyStaffGroup>> GetFamilyStaffAsync();

    // Parents: write to one of them (opens the conversation if needed).
    Task<ConversationDetails> MessageStaffAsync(StartConversationRequest request);

    Task<ConversationMessageItem> SendMessageAsync(
        int conversationId,
        SendMessageRequest request);
}