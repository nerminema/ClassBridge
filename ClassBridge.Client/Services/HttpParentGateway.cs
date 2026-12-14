using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public sealed class HttpParentGateway(HttpClient http) : IParentGateway
{
    public Task<List<FamilyChild>> GetFamilyAsync() =>
        SendAsync<List<FamilyChild>>(HttpMethod.Get, "api/family");

    public Task<List<FamilyLinkRequest>> GetLinkRequestsAsync() =>
        SendAsync<List<FamilyLinkRequest>>(HttpMethod.Get, "api/family/link-requests");

    public async Task<bool> AnswerLinkRequestAsync(string studentUserId, bool accept)
    {
        try
        {
            await SendAsync<object>(HttpMethod.Post,
                $"api/family/link-requests/{Uri.EscapeDataString(studentUserId)}/{(accept ? "accept" : "decline")}",
                new { }, expectBody: false);
            return true;
        }
        catch (ParentOperationException exception) when (exception.StatusCode == 404) { return false; }
    }

    public Task<List<FamilyReport>> GetPublishedReportsAsync() =>
        SendAsync<List<FamilyReport>>(HttpMethod.Get, "api/family/reports");

    public Task<FamilyPaymentResult> PayChildGroupAsync(int profileId, int groupId) =>
        SendAsync<FamilyPaymentResult>(HttpMethod.Post,
            $"api/family/{profileId}/groups/{groupId}/pay", new { });

    public Task<FamilyPaymentResult> PayChildLessonAsync(int profileId, int lessonId) =>
        SendAsync<FamilyPaymentResult>(HttpMethod.Post,
            $"api/family/{profileId}/lessons/{lessonId}/pay", new { });

    public Task<ParentListResponse> GetParentsAsync(string? search, int page = 1) =>
        SendAsync<ParentListResponse>(HttpMethod.Get,
            $"api/parents?page={page}&search={Uri.EscapeDataString(search ?? string.Empty)}");

    public Task<ParentDetailsResponse> GetParentAsync(string userId) =>
        SendAsync<ParentDetailsResponse>(HttpMethod.Get, $"api/parents/{Uri.EscapeDataString(userId)}");

    public Task<CreateParentResponse> CreateParentAsync(CreateParentRequest request) =>
        SendAsync<CreateParentResponse>(HttpMethod.Post, "api/parents", request);

    public Task<ParentDetailsResponse> UpdateParentAsync(string userId, SaveParentRequest request) =>
        SendAsync<ParentDetailsResponse>(HttpMethod.Put, $"api/parents/{Uri.EscapeDataString(userId)}", request);

    public Task<ResendInvitationResponse> ResendInvitationAsync(string userId) =>
        SendAsync<ResendInvitationResponse>(HttpMethod.Post,
            $"api/parents/{Uri.EscapeDataString(userId)}/invitation", new { });

    public Task<ParentLinkListResponse> GetLinksAsync(string? filter) =>
        SendAsync<ParentLinkListResponse>(HttpMethod.Get,
            $"api/parents/links?filter={Uri.EscapeDataString(filter ?? string.Empty)}");

    public Task<ParentLinkOptionsResponse> GetLinkOptionsAsync() =>
        SendAsync<ParentLinkOptionsResponse>(HttpMethod.Get, "api/parents/links/options");

    public Task CreateLinkAsync(CreateParentLinkRequest request) =>
        SendAsync<object>(HttpMethod.Post, "api/parents/links", request, expectBody: false);

    public Task ApproveLinkAsync(int studentId) =>
        SendAsync<object>(HttpMethod.Post, $"api/parents/links/{studentId}/approve", new { }, expectBody: false);

    public Task RevokeLinkAsync(int studentId) =>
        SendAsync<object>(HttpMethod.Post, $"api/parents/links/{studentId}/revoke", new { }, expectBody: false);

    private async Task<T> SendAsync<T>(HttpMethod method, string url, object? body = null, bool expectBody = true)
    {
        using var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            // Every write carries the antiforgery request token.
            using var tokenResponse = await http.GetAsync("api/antiforgery-token");
            await EnsureSuccessAsync(tokenResponse);
            var token = await tokenResponse.Content.ReadFromJsonAsync<TokenResponse>();
            if (string.IsNullOrWhiteSpace(token?.Token))
                throw new ParentOperationException(400, "Please reload the page and try again.");
            request.Headers.Add("X-CSRF-TOKEN", token.Token);
            request.Content = JsonContent.Create(body, body.GetType());
        }

        using var response = await http.SendAsync(request);
        await EnsureSuccessAsync(response);
        if (!expectBody) return default!;
        try
        {
            return await response.Content.ReadFromJsonAsync<T>()
                ?? throw new ParentOperationException(502, "The server returned an empty response.");
        }
        catch (JsonException)
        {
            throw new ParentOperationException(502, "The server returned an unexpected response. Please sign in again.");
        }
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode) return;
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new ParentOperationException(401, "Your session has expired. Please sign in again.");
        if (response.StatusCode == HttpStatusCode.Forbidden)
            throw new ParentOperationException(403, "An active teacher workspace is required.");

        string message = response.StatusCode switch
        {
            HttpStatusCode.NotFound => "That record could not be found in your workspace.",
            HttpStatusCode.BadRequest => "Check the fields, or reload the page and try again.",
            HttpStatusCode.Conflict => "This record changed. Reload and try again.",
            _ => "The request could not be completed. Please try again."
        };
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict or HttpStatusCode.NotFound)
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
        throw new ParentOperationException((int)response.StatusCode, message);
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
