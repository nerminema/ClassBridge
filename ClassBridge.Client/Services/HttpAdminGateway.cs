using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public sealed class HttpAdminGateway(HttpClient http) : IAdminGateway
{
    private static string E(string? value) => Uri.EscapeDataString(value ?? string.Empty);

    public Task<AdminOverview> GetOverviewAsync() => SendAsync<AdminOverview>(HttpMethod.Get, "api/admin/overview");

    public Task<AdminUserListResponse> GetUsersAsync(string? search, string? role, string? status, int page) =>
        SendAsync<AdminUserListResponse>(HttpMethod.Get,
            $"api/admin/users?search={E(search)}&role={E(role)}&status={E(status)}&page={page}");

    public Task<AdminUserDetails> GetUserAsync(string userId) =>
        SendAsync<AdminUserDetails>(HttpMethod.Get, $"api/admin/users/{E(userId)}");

    public Task<AdminActionResult> SetDisabledAsync(string userId, bool disabled) =>
        SendAsync<AdminActionResult>(HttpMethod.Post, $"api/admin/users/{E(userId)}/{(disabled ? "disable" : "enable")}", new { });

    public Task<AdminActionResult> UnlockAsync(string userId) =>
        SendAsync<AdminActionResult>(HttpMethod.Post, $"api/admin/users/{E(userId)}/unlock", new { });

    public Task<AdminActionResult> SendPasswordResetAsync(string userId) =>
        SendAsync<AdminActionResult>(HttpMethod.Post, $"api/admin/users/{E(userId)}/password-reset", new { });

    public Task<AdminActionResult> SetAccountTypeAsync(string userId, string role) =>
        SendAsync<AdminActionResult>(HttpMethod.Post, $"api/admin/users/{E(userId)}/role", new SetUserRoleRequest { Role = role });

    public Task<AdminActionResult> SetAdminAsync(string userId, bool isAdmin) =>
        SendAsync<AdminActionResult>(HttpMethod.Post, $"api/admin/users/{E(userId)}/admin", new SetAdminRequest { IsAdmin = isAdmin });

    public Task<AdminActionResult> SetPlatformFeeDiscountAsync(string userId, decimal? discountPercent) =>
        SendAsync<AdminActionResult>(HttpMethod.Post, $"api/admin/users/{E(userId)}/fee-discount",
            new SetPlatformFeeDiscountRequest { DiscountPercent = discountPercent });

    public Task<AdminGroupListResponse> GetGroupsAsync(string? search, string? status, int page) =>
        SendAsync<AdminGroupListResponse>(HttpMethod.Get, $"api/admin/groups?search={E(search)}&status={E(status)}&page={page}");

    public Task<AdminGroupInspection> InspectGroupAsync(int groupId) =>
        SendAsync<AdminGroupInspection>(HttpMethod.Get, $"api/admin/groups/{groupId}");

    public Task<AdminActionResult> SetPayoutMinimumAsync(int groupId, int minStudents) =>
        SendAsync<AdminActionResult>(HttpMethod.Post, $"api/admin/groups/{groupId}/payout-minimum", new SetPayoutMinimumRequest { MinStudents = minStudents });

    public Task<AdminActionResult> SuspendGroupAsync(int groupId, string? reason) =>
        SendAsync<AdminActionResult>(HttpMethod.Post, $"api/admin/groups/{groupId}/suspend", new SuspendGroupRequest { Reason = reason });

    public Task<AdminActionResult> ReactivateGroupAsync(int groupId) =>
        SendAsync<AdminActionResult>(HttpMethod.Post, $"api/admin/groups/{groupId}/reactivate", new { });

    public Task<List<AdminOrganizationItem>> GetOrganizationsAsync(string? search) =>
        SendAsync<List<AdminOrganizationItem>>(HttpMethod.Get, $"api/admin/organizations?search={E(search)}");

    public Task<AdminActionResult> SetOrganizationActiveAsync(int organizationId, bool active) =>
        SendAsync<AdminActionResult>(HttpMethod.Post,
            $"api/admin/organizations/{organizationId}/{(active ? "enable" : "disable")}", new { });

    public Task<AdminPaymentListResponse> GetPaymentsAsync(AdminPaymentQuery query) =>
        SendAsync<AdminPaymentListResponse>(HttpMethod.Get, $"api/admin/payments?{query.ToQueryString()}");

    public Task<AdminPayoutsResponse> GetPayoutsAsync() => SendAsync<AdminPayoutsResponse>(HttpMethod.Get, "api/admin/payouts");

    public Task<AdminActionResult> RecordPayoutAsync(RecordPayoutRequest request) =>
        SendAsync<AdminActionResult>(HttpMethod.Post, "api/admin/payouts", request);

    public Task<AdminProvidersResponse> GetProvidersAsync() => SendAsync<AdminProvidersResponse>(HttpMethod.Get, "api/admin/providers");

    public Task<AdminActionResult> SaveProvidersAsync(SaveProvidersRequest request) =>
        SendAsync<AdminActionResult>(HttpMethod.Put, "api/admin/providers", request);

    public Task<AdminAiSettings> GetAiSettingsAsync() => SendAsync<AdminAiSettings>(HttpMethod.Get, "api/admin/ai");

    public Task<AdminActionResult> SetAiAssistantAsync(bool enabled) =>
        SendAsync<AdminActionResult>(HttpMethod.Post, $"api/admin/ai/assistant/{(enabled ? "enable" : "disable")}", new { });

    public Task<AdminActionResult> SaveAiKeyAsync(SaveAiKeyRequest request) =>
        SendAsync<AdminActionResult>(HttpMethod.Put, "api/admin/ai/key", request);

    // The empty body makes SendAsync add the antiforgery token.
    public Task<AdminActionResult> RemoveAiKeyAsync() =>
        SendAsync<AdminActionResult>(HttpMethod.Delete, "api/admin/ai/key", new { });

    public Task<AdminAuditListResponse> GetAuditAsync(string? search, int page) =>
        SendAsync<AdminAuditListResponse>(HttpMethod.Get, $"api/admin/audit?search={E(search)}&page={page}");

    private async Task<T> SendAsync<T>(HttpMethod method, string url, object? body = null)
    {
        using var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            using var tokenResponse = await http.GetAsync("api/antiforgery-token");
            await EnsureSuccessAsync(tokenResponse);
            var token = await tokenResponse.Content.ReadFromJsonAsync<TokenResponse>();
            if (string.IsNullOrWhiteSpace(token?.Token))
                throw new AdminOperationException(400, "Please reload the page and try again.");
            request.Headers.Add("X-CSRF-TOKEN", token.Token);
            request.Content = JsonContent.Create(body, body.GetType());
        }

        using var response = await http.SendAsync(request);
        await EnsureSuccessAsync(response);
        try
        {
            return await response.Content.ReadFromJsonAsync<T>()
                   ?? throw new AdminOperationException(502, "The server returned an empty response.");
        }
        catch (JsonException)
        {
            throw new AdminOperationException(502, "The server returned an unexpected response. Please sign in again.");
        }
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode) return;
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new AdminOperationException(401, "Your session has expired. Please sign in again.");
        if (response.StatusCode == HttpStatusCode.Forbidden)
            throw new AdminOperationException(403, "Only platform admins can do this.");

        string message = "The request could not be completed. Please try again.";
        try
        {
            var problem = await response.Content.ReadFromJsonAsync<ApiProblem>();
            var errors = problem?.Errors?.Values.SelectMany(v => v).ToArray();
            if (errors is { Length: > 0 }) message = string.Join(" ", errors);
            else if (!string.IsNullOrWhiteSpace(problem?.Detail)) message = problem.Detail;
        }
        catch (JsonException) { }
        catch (NotSupportedException) { }
        throw new AdminOperationException((int)response.StatusCode, message);
    }

    private sealed class TokenResponse { public string? Token { get; set; } }

    private sealed class ApiProblem
    {
        public string? Detail { get; set; }
        public Dictionary<string, string[]>? Errors { get; set; }
    }
}
