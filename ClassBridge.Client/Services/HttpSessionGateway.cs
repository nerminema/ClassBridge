using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public sealed class HttpSessionGateway : ISessionGateway
{
    private readonly HttpClient _httpClient;

    public HttpSessionGateway(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<List<SessionItem>> GetSessionsAsync(
        DateTime fromUtc,
        DateTime toUtc,
        int? groupId = null)
    {
        var url =
            $"api/sessions?from={Uri.EscapeDataString(ToIso(fromUtc))}" +
            $"&to={Uri.EscapeDataString(ToIso(toUtc))}";

        if (groupId is > 0)
        {
            url += $"&groupId={groupId}";
        }

        using var response = await _httpClient.GetAsync(url);
        await EnsureSuccessAsync(response);

        return await response.Content
            .ReadFromJsonAsync<List<SessionItem>>() ?? [];
    }

    public async Task<SessionItem?> GetSessionAsync(int id)
    {
        using var response = await _httpClient.GetAsync($"api/sessions/{id}");

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response);

        return await response.Content.ReadFromJsonAsync<SessionItem>();
    }

    public Task<SessionItem> CreateSessionAsync(SaveSessionRequest request)
    {
        return SendAsync(HttpMethod.Post, "api/sessions", request);
    }

    public Task<SessionItem> UpdateSessionAsync(
        int id,
        SaveSessionRequest request)
    {
        return SendAsync(HttpMethod.Put, $"api/sessions/{id}", request);
    }

    public Task<SessionItem> CancelSessionAsync(
        int id,
        CancelSessionRequest request)
    {
        return SendAsync(
            HttpMethod.Post,
            $"api/sessions/{id}/cancel",
            request);
    }

    private async Task<SessionItem> SendAsync(
        HttpMethod method,
        string url,
        object body)
    {
        using var request = new HttpRequestMessage(method, url);

        request.Headers.Add("X-CSRF-TOKEN", await GetAntiforgeryTokenAsync());
        request.Content = JsonContent.Create(body);

        using var response = await _httpClient.SendAsync(request);
        await EnsureSuccessAsync(response);

        return await response.Content.ReadFromJsonAsync<SessionItem>()
            ?? throw new InvalidOperationException(
                "The server returned an empty response.");
    }

    // The antiforgery token endpoint already exists in StudentsController.
    private async Task<string> GetAntiforgeryTokenAsync()
    {
        var result = await _httpClient
            .GetFromJsonAsync<AntiforgeryResponse>(
                "api/students/antiforgery-token");

        return result?.Token
            ?? throw new InvalidOperationException(
                "Could not get the antiforgery token.");
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        switch (response.StatusCode)
        {
            case HttpStatusCode.Unauthorized:
            case HttpStatusCode.Forbidden:
                throw new UnauthorizedAccessException();

            case HttpStatusCode.NotFound:
                throw new KeyNotFoundException("Session not found.");

            case HttpStatusCode.BadRequest:
                ProblemResponse? problem = null;

                try
                {
                    problem = await response.Content
                        .ReadFromJsonAsync<ProblemResponse>();
                }
                catch
                {
                    // Fall back to the generic message below.
                }

                throw new ValidationException(
                    problem?.Detail ?? "The request is not valid.");

            default:
                response.EnsureSuccessStatusCode();
                break;
        }
    }

    private static string ToIso(DateTime value)
    {
        var utc = value.Kind == DateTimeKind.Local
            ? value.ToUniversalTime()
            : DateTime.SpecifyKind(value, DateTimeKind.Utc);

        return utc.ToString("O");
    }

    private sealed class AntiforgeryResponse
    {
        public string? Token { get; set; }
    }

    private sealed class ProblemResponse
    {
        public string? Detail { get; set; }
    }
}