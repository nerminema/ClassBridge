using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public sealed class HttpStudentGateway(HttpClient http) : IStudentGateway
{
    public Task<StudentListResponse> GetStudentsAsync(string? search, int page = 1,
        bool includeArchived = false, int? groupId = null) =>
        SendAsync<StudentListResponse>(HttpMethod.Get,
            $"api/students?page={page}&includeArchived={includeArchived.ToString().ToLowerInvariant()}&search={Uri.EscapeDataString(search ?? string.Empty)}" +
            (groupId is > 0 ? $"&groupId={groupId}" : string.Empty));

    public Task<StudentDetailsResponse> GetStudentAsync(int id) =>
        SendAsync<StudentDetailsResponse>(HttpMethod.Get, $"api/students/{id}");

    public Task<StudentHistoryResponse> GetHistoryAsync(int id) =>
        SendAsync<StudentHistoryResponse>(HttpMethod.Get, $"api/students/{id}/history");

    public Task<StudentDetailsResponse> CreateStudentAsync(CreateStudentRequest request) =>
        SendAsync<StudentDetailsResponse>(HttpMethod.Post, "api/students", request);

    public Task<StudentDetailsResponse> UpdateStudentAsync(int id, UpdateStudentRequest request) =>
        SendAsync<StudentDetailsResponse>(HttpMethod.Put, $"api/students/{id}", request);

    public Task<StudentDetailsResponse> ArchiveStudentAsync(int id, ChangeStudentStatusRequest request) =>
        SendAsync<StudentDetailsResponse>(HttpMethod.Post, $"api/students/{id}/archive", request);

    public Task<StudentDetailsResponse> RestoreStudentAsync(int id, ChangeStudentStatusRequest request) =>
        SendAsync<StudentDetailsResponse>(HttpMethod.Post, $"api/students/{id}/restore", request);

    // A body (empty) makes SendAsync add the antiforgery token.
    public Task<StudentDetailsResponse> RemoveFlagAsync(int id) =>
        SendAsync<StudentDetailsResponse>(HttpMethod.Post, $"api/students/{id}/unflag", new { });

    private async Task<T> SendAsync<T>(HttpMethod method, string url, object? body = null)
    {
        using var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            // Same-origin browser cookies carry authentication. A request token
            // must accompany every write; never disable antiforgery validation.
            using var tokenResponse = await http.GetAsync("api/students/antiforgery-token");
            await EnsureSuccessAsync(tokenResponse);
            var token = await tokenResponse.Content.ReadFromJsonAsync<TokenResponse>();
            if (string.IsNullOrWhiteSpace(token?.Token))
                throw new StudentOperationException(400, "Please reload the page and try again.");
            request.Headers.Add("X-CSRF-TOKEN", token.Token);
            request.Content = JsonContent.Create(body, body.GetType());
        }

        using var response = await http.SendAsync(request);
        await EnsureSuccessAsync(response);
        try
        {
            return await response.Content.ReadFromJsonAsync<T>()
                ?? throw new StudentOperationException(502, "The server returned an empty response.");
        }
        catch (JsonException)
        {
            throw new StudentOperationException(502, "The server returned an unexpected response. Please sign in again.");
        }
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode) return;
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new StudentOperationException(401, "Your session has expired. Please sign in again.");
        if (response.StatusCode == HttpStatusCode.Forbidden)
            throw new StudentOperationException(403, "An active teacher workspace is required.");
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new StudentOperationException(404, "The student could not be found in your workspace.");

        string message = response.StatusCode switch
        {
            HttpStatusCode.BadRequest => "Check the fields, or reload the page and try again.",
            HttpStatusCode.Conflict => "This student changed. Reload the latest record before saving.",
            _ => "The request could not be completed. Please try again."
        };
        // Expose only expected ProblemDetails from validation/conflict responses.
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict)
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
        throw new StudentOperationException((int)response.StatusCode, message);
    }

    private sealed class TokenResponse
    {
        public TokenResponse() { }
        public string? Token { get; set; }
    }
    private sealed class ApiProblem
    {
        public ApiProblem() { }
        public string? Detail { get; set; }
        public Dictionary<string, string[]>? Errors { get; set; }
    }
}
