using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IComplaintGateway
{
    Task<ComplaintListResponse> GetComplaintsAsync(
        ComplaintStatus? status,
        int page);

    // Throws KeyNotFoundException when the complaint does not exist.
    Task<ComplaintDetails> GetComplaintAsync(int id);

    // Teachers only: parents and students a complaint can be addressed to.
    Task<List<ConversationRecipient>> GetRecipientsAsync();

    Task<ComplaintDetails> SubmitComplaintAsync(SubmitComplaintRequest request);

    Task<ComplaintDetails> UpdateStatusAsync(
        int id,
        UpdateComplaintStatusRequest request);
}