using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public interface IAdminGateway
{
    Task<AdminOverview> GetOverviewAsync();

    Task<AdminUserListResponse> GetUsersAsync(string? search, string? role, string? status, int page);
    Task<AdminUserDetails> GetUserAsync(string userId);
    Task<AdminActionResult> SetDisabledAsync(string userId, bool disabled);
    Task<AdminActionResult> UnlockAsync(string userId);
    Task<AdminActionResult> SendPasswordResetAsync(string userId);
    Task<AdminActionResult> SetAccountTypeAsync(string userId, string role);
    Task<AdminActionResult> SetAdminAsync(string userId, bool isAdmin);
    Task<AdminActionResult> SetPlatformFeeDiscountAsync(string userId, decimal? discountPercent);

    Task<AdminGroupListResponse> GetGroupsAsync(string? search, string? status, int page);
    Task<AdminGroupInspection> InspectGroupAsync(int groupId);
    Task<AdminActionResult> SetPayoutMinimumAsync(int groupId, int minStudents);
    Task<AdminActionResult> SuspendGroupAsync(int groupId, string? reason);
    Task<AdminActionResult> ReactivateGroupAsync(int groupId);

    Task<List<AdminOrganizationItem>> GetOrganizationsAsync(string? search);
    Task<AdminActionResult> SetOrganizationActiveAsync(int organizationId, bool active);

    Task<AdminPaymentListResponse> GetPaymentsAsync(AdminPaymentQuery query);
    Task<AdminPayoutsResponse> GetPayoutsAsync();
    Task<AdminActionResult> RecordPayoutAsync(RecordPayoutRequest request);
    Task<AdminProvidersResponse> GetProvidersAsync();
    Task<AdminActionResult> SaveProvidersAsync(SaveProvidersRequest request);

    Task<AdminAiSettings> GetAiSettingsAsync();
    Task<AdminActionResult> SetAiAssistantAsync(bool enabled);
    Task<AdminActionResult> SaveAiKeyAsync(SaveAiKeyRequest request);
    Task<AdminActionResult> RemoveAiKeyAsync();

    Task<AdminAuditListResponse> GetAuditAsync(string? search, int page);
}
