using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IReferralGateway
{
    // Admins.
    Task<AdminReferrersResponse> GetReferrersAsync();
    Task<ReferrerKey> CreateAsync(CreateReferrerRequest request);
    Task<ReferrerKey> NewKeyAsync(string referrerUserId);
    Task<AdminActionResult> SetShareAsync(string referrerUserId, decimal percent);
    Task<AdminActionResult> AddTeacherAsync(string referrerUserId, string teacherUserId);
    Task<AdminActionResult> RemoveTeacherAsync(string referrerUserId, string teacherUserId);
    Task<AdminActionResult> RecordPayoutAsync(RecordReferralPayoutRequest request);

    // The signed-in referrer.
    Task<ReferrerSummary> GetMineAsync();
    Task<AdminActionResult> SaveWithdrawalAsync(SaveWithdrawalRequest request);
    Task<AdminActionResult> RequestWithdrawalAsync();
}
