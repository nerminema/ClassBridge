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

    Task<ConversationMessageItem> SendMessageAsync(
        int conversationId,
        SendMessageRequest request);
}