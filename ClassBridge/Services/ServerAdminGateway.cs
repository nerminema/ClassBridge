using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

// Server rendering calls the admin service directly with the signed-in user.
public sealed class ServerAdminGateway(
    AdminService admin,
    AuthenticationStateProvider authentication,
    NavigationManager navigation) : IAdminGateway
{
    private async Task<ClaimsPrincipal> U() => (await authentication.GetAuthenticationStateAsync()).User;

    public async Task<AdminOverview> GetOverviewAsync() => await admin.GetOverviewAsync(await U());

    public async Task<AdminUserListResponse> GetUsersAsync(string? search, string? role, string? status, int page) =>
        await admin.GetUsersAsync(await U(), search, role, status, page);

    public async Task<AdminUserDetails> GetUserAsync(string userId) => await admin.GetUserAsync(await U(), userId);

    public async Task<AdminActionResult> SetDisabledAsync(string userId, bool disabled) =>
        await admin.SetDisabledAsync(await U(), userId, disabled);

    public async Task<AdminActionResult> UnlockAsync(string userId) => await admin.UnlockAsync(await U(), userId);

    public async Task<AdminActionResult> SendPasswordResetAsync(string userId) =>
        await admin.SendPasswordResetAsync(await U(), userId, navigation.BaseUri);

    public async Task<AdminActionResult> SetAccountTypeAsync(string userId, string role) =>
        await admin.SetAccountTypeAsync(await U(), userId, new SetUserRoleRequest { Role = role });

    public async Task<AdminActionResult> SetAdminAsync(string userId, bool isAdmin) =>
        await admin.SetAdminAsync(await U(), userId, isAdmin);

    public async Task<AdminActionResult> SetPlatformFeeDiscountAsync(string userId, decimal? discountPercent) =>
        await admin.SetPlatformFeeDiscountAsync(await U(), userId, new SetPlatformFeeDiscountRequest { DiscountPercent = discountPercent });

    public async Task<AdminGroupListResponse> GetGroupsAsync(string? search, string? status, int page) =>
        await admin.GetGroupsAsync(await U(), search, status, page);

    public async Task<AdminGroupInspection> InspectGroupAsync(int groupId) =>
        await admin.InspectGroupAsync(await U(), groupId);

    public async Task<AdminActionResult> SetPayoutMinimumAsync(int groupId, int minStudents) =>
        await admin.SetPayoutMinimumAsync(await U(), groupId, new SetPayoutMinimumRequest { MinStudents = minStudents });

    public async Task<AdminActionResult> SuspendGroupAsync(int groupId, string? reason) =>
        await admin.SetGroupSuspendedAsync(await U(), groupId, true, reason);

    public async Task<AdminActionResult> ReactivateGroupAsync(int groupId) =>
        await admin.SetGroupSuspendedAsync(await U(), groupId, false, null);

    public async Task<List<AdminOrganizationItem>> GetOrganizationsAsync(string? search) =>
        await admin.GetOrganizationsAsync(await U(), search);

    public async Task<AdminActionResult> SetOrganizationActiveAsync(int organizationId, bool active) =>
        await admin.SetOrganizationActiveAsync(await U(), organizationId, active);

    public async Task<AdminPaymentListResponse> GetPaymentsAsync(AdminPaymentQuery query) =>
        await admin.GetPaymentsAsync(await U(), query);

    public async Task<AdminPayoutsResponse> GetPayoutsAsync() => await admin.GetPayoutsAsync(await U());

    public async Task<AdminActionResult> RecordPayoutAsync(RecordPayoutRequest request) =>
        await admin.RecordPayoutAsync(await U(), request);

    public async Task<AdminProvidersResponse> GetProvidersAsync() => await admin.GetProvidersAsync(await U());

    public async Task<AdminActionResult> SaveProvidersAsync(SaveProvidersRequest request) =>
        await admin.SaveProvidersAsync(await U(), request);

    public async Task<AdminAiSettings> GetAiSettingsAsync() => await admin.GetAiSettingsAsync(await U());

    public async Task<AdminActionResult> SetAiAssistantAsync(bool enabled) =>
        await admin.SetAiAssistantAsync(await U(), enabled);

    public async Task<AdminActionResult> SaveAiKeyAsync(SaveAiKeyRequest request) =>
        await admin.SaveAiKeyAsync(await U(), request);

    public async Task<AdminActionResult> RemoveAiKeyAsync() => await admin.RemoveAiKeyAsync(await U());

    public async Task<AdminAuditListResponse> GetAuditAsync(string? search, int page) =>
        await admin.GetAuditAsync(await U(), search, page);
}
