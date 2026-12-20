using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

// Server only: the teacher's own payments, read straight from the database.
public interface IEarningsGateway
{
    // An empty list of groups means all of them. The dates narrow the totals and the list.
    Task<EarningsView> GetAsync(IReadOnlyCollection<int> groupIds, DateOnly? from, DateOnly? to);

    // Where the teacher's money is sent (InstaPay, a mobile wallet or a bank account).
    Task<AdminActionResult> SaveWithdrawalAsync(SaveWithdrawalRequest request);

    // Asks for everything that is available; an admin sends it and records the payout.
    Task<AdminActionResult> RequestWithdrawalAsync();
}
