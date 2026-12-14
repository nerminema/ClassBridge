using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

// Server rendering calls the referral service directly with the signed-in user.
public sealed class ServerReferralGateway(
    ReferralService referrals,
    AuthenticationStateProvider authentication) : IReferralGateway
{
    private async Task<ClaimsPrincipal> U() => (await authentication.GetAuthenticationStateAsync()).User;

    public async Task<AdminReferrersResponse> GetReferrersAsync() => await referrals.GetReferrersAsync(await U());

    public async Task<ReferrerKey> CreateAsync(CreateReferrerRequest request) =>
        await referrals.CreateAsync(await U(), request);

    public async Task<ReferrerKey> NewKeyAsync(string referrerUserId) =>
        await referrals.NewKeyAsync(await U(), referrerUserId);

    public async Task<AdminActionResult> SetShareAsync(string referrerUserId, decimal percent) =>
        await referrals.SetShareAsync(await U(), referrerUserId, new SetReferrerShareRequest { SharePercent = percent });

    public async Task<AdminActionResult> AddTeacherAsync(string referrerUserId, string teacherUserId) =>
        await referrals.AddTeacherAsync(await U(), referrerUserId, teacherUserId);

    public async Task<AdminActionResult> RemoveTeacherAsync(string referrerUserId, string teacherUserId) =>
        await referrals.RemoveTeacherAsync(await U(), referrerUserId, teacherUserId);

    public async Task<AdminActionResult> RecordPayoutAsync(RecordReferralPayoutRequest request) =>
        await referrals.RecordPayoutAsync(await U(), request);

    public async Task<ReferrerSummary> GetMineAsync() => await referrals.GetMineAsync(await U());

    public async Task<AdminActionResult> SaveWithdrawalAsync(SaveWithdrawalRequest request) =>
        await referrals.SaveWithdrawalAsync(await U(), request);

    public async Task<AdminActionResult> RequestWithdrawalAsync() => await referrals.RequestWithdrawalAsync(await U());
}
