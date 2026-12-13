using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public sealed class HttpWorkspaceGateway(HttpClient http) : IWorkspaceGateway
{
    public Task<List<AssistantAccess>> GetPermissionsAsync() =>
        SendAsync<List<AssistantAccess>>(HttpMethod.Get, "api/workspace/permissions");

    public Task SavePermissionsAsync(ChangeAssistantAccess change) =>
        SendAsync(HttpMethod.Put, "api/workspace/permissions", change);

    public Task<WorkspaceProfile> GetProfileAsync() =>
        SendAsync<WorkspaceProfile>(HttpMethod.Get, "api/workspace/profile");

    public Task<WorkspaceProfile> SaveProfileAsync(WorkspaceProfile profile) =>
        SendAsync<WorkspaceProfile>(HttpMethod.Put, "api/workspace/profile", profile);

    public Task<List<SubjectItem>> GetSubjectsAsync(bool includeArchived) =>
        SendAsync<List<SubjectItem>>(HttpMethod.Get, $"api/workspace/subjects?includeArchived={Bool(includeArchived)}");

    public Task<SubjectItem> SaveSubjectAsync(int? id, SaveSubjectRequest request) =>
        id is null
            ? SendAsync<SubjectItem>(HttpMethod.Post, "api/workspace/subjects", request)
            : SendAsync<SubjectItem>(HttpMethod.Put, $"api/workspace/subjects/{id}", request);

    public Task SetSubjectArchivedAsync(int id, bool archived) =>
        SendAsync(HttpMethod.Post, $"api/workspace/subjects/{id}/{(archived ? "archive" : "restore")}");

    public Task<List<TermItem>> GetTermsAsync(bool includeArchived) =>
        SendAsync<List<TermItem>>(HttpMethod.Get, $"api/workspace/terms?includeArchived={Bool(includeArchived)}");

    public Task<TermItem> SaveTermAsync(int? id, SaveTermRequest request) =>
        id is null
            ? SendAsync<TermItem>(HttpMethod.Post, "api/workspace/terms", request)
            : SendAsync<TermItem>(HttpMethod.Put, $"api/workspace/terms/{id}", request);

    public Task SetTermArchivedAsync(int id, bool archived) =>
        SendAsync(HttpMethod.Post, $"api/workspace/terms/{id}/{(archived ? "archive" : "restore")}");

    public Task<List<StaffMemberItem>> GetStaffAsync() =>
        SendAsync<List<StaffMemberItem>>(HttpMethod.Get, "api/workspace/staff");

    public Task AssignStaffAsync(AssignStaffRequest request) =>
        SendAsync(HttpMethod.Post, "api/workspace/staff", request);

    public Task UnassignStaffAsync(string userId, int groupId) =>
        SendAsync(HttpMethod.Delete, $"api/workspace/staff/{Uri.EscapeDataString(userId)}/groups/{groupId}");

    public Task<GroupFormOptions> GetGroupFormOptionsAsync() =>
        SendAsync<GroupFormOptions>(HttpMethod.Get, "api/workspace/group-form-options");

    public Task<WorkspaceAuditListResponse> GetAuditAsync(string? search, string? type, int page) =>
        SendAsync<WorkspaceAuditListResponse>(HttpMethod.Get,
            $"api/workspace/audit?page={page}&search={E(search)}&type={E(type)}");

    public Task<ArchivedRecordsResponse> GetArchivedAsync(string? search, string? type, int page) =>
        SendAsync<ArchivedRecordsResponse>(HttpMethod.Get,
            $"api/workspace/archive?page={page}&search={E(search)}&type={E(type)}");

    public Task RestoreAsync(string type, int id) =>
        SendAsync(HttpMethod.Post, $"api/workspace/archive/{Uri.EscapeDataString(type)}/{id}/restore");

    private static string E(string? value) => Uri.EscapeDataString(value ?? string.Empty);

    private static string Bool(bool value) => value ? "true" : "false";

    private async Task SendAsync(HttpMethod method, string url, object? body = null)
    {
        using var response = await SendRawAsync(method, url, body);
    }

    private async Task<T> SendAsync<T>(HttpMethod method, string url, object? body = null)
    {
        using var response = await SendRawAsync(method, url, body);
        try
        {
            return await response.Content.ReadFromJsonAsync<T>()
                ?? throw new WorkspaceOperationException(502, "The server returned an empty response.");
        }
        catch (JsonException)
        {
            throw new WorkspaceOperationException(502, "The server returned an unexpected response. Please sign in again.");
        }
    }

    private async Task<HttpResponseMessage> SendRawAsync(HttpMethod method, string url, object? body)
    {
        using var request = new HttpRequestMessage(method, url);

        if (method != HttpMethod.Get)
        {
            // Every write carries the antiforgery token.
            var token = await http.GetFromJsonAsync<TokenResponse>("api/antiforgery-token");
            if (string.IsNullOrWhiteSpace(token?.Token))
                throw new WorkspaceOperationException(400, "Please reload the page and try again.");
            request.Headers.Add("X-CSRF-TOKEN", token.Token);
        }

        if (body is not null)
            request.Content = JsonContent.Create(body, body.GetType());

        var response = await http.SendAsync(request);
        if (response.IsSuccessStatusCode) return response;

        using (response)
        {
            var message = response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => "Your session has expired. Please sign in again.",
                HttpStatusCode.Forbidden => "An active teacher workspace is required.",
                HttpStatusCode.NotFound => "The record could not be found. Reload the page.",
                _ => "The request could not be completed. Please try again."
            };

            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound or HttpStatusCode.Conflict)
            {
                try
                {
                    var problem = await response.Content.ReadFromJsonAsync<ApiProblem>();
                    var errors = problem?.Errors?.Values.SelectMany(values => values).ToArray();
                    if (errors is { Length: > 0 }) message = string.Join(" ", errors);
                    else if (!string.IsNullOrWhiteSpace(problem?.Detail)) message = problem.Detail;
                }
                catch (JsonException) { }
                catch (NotSupportedException) { }
            }

            throw new WorkspaceOperationException((int)response.StatusCode, message);
        }
    }

    private sealed class TokenResponse
    {
        public string? Token { get; set; }
    }

    private sealed class ApiProblem
    {
        public string? Detail { get; set; }
        public Dictionary<string, string[]>? Errors { get; set; }
    }
}
