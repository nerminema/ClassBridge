using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IGroupPriceRequestGateway
{
    // The organization: the owner and managers with the money permission.
    Task RequestAsync(int groupId, NewPriceRequest request);

    Task CancelAsync(int requestId);

    // The teacher who owns the group.
    Task<PriceRequestItem?> GetForGroupAsync(int groupId);

    Task<List<int>> GetGroupsAwaitingMeAsync();

    Task AnswerAsync(int requestId, bool accept, string? note);
}
