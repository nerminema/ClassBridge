using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public sealed class HttpNotificationGateway : INotificationGateway
{
    private readonly HttpClient _httpClient;

    public HttpNotificationGateway(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<NotificationListResponse> GetNotificationsAsync(
        NotificationFilter filter,
        int page = 1)
    {
        using var response = await _httpClient.GetAsync(
            $"api/notifications?filter={filter}&page={page}");

        await EnsureSuccessAsync(response);

        return await response.Content
            .ReadFromJsonAsync<NotificationListResponse>()
            ?? throw new InvalidOperationException(
                "The server returned an empty response.");
    }

    public async Task<int> GetUnreadCountAsync()
    {
        using var response = await _httpClient.GetAsync(
            "api/notifications/unread-count");

        await EnsureSuccessAsync(response);

        return await response.Content.ReadFromJsonAsync<int>();
    }

    public async Task MarkAsReadAsync(int id)
    {
        using var response = await PostAsync($"api/notifications/{id}/read");
        await EnsureSuccessAsync(response);
    }

    public async Task DeleteAsync(int id)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"api/notifications/{id}");

        request.Headers.Add("X-CSRF-TOKEN", await GetAntiforgeryTokenAsync());

        using var response = await _httpClient.SendAsync(request);
        await EnsureSuccessAsync(response);
    }

    public async Task<int> MarkAllAsReadAsync()
    {
        using var response = await PostAsync("api/notifications/read-all");
        await EnsureSuccessAsync(response);

        return await response.Content.ReadFromJsonAsync<int>();
    }

    private async Task<HttpResponseMessage> PostAsync(string url)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url);

        request.Headers.Add("X-CSRF-TOKEN", await GetAntiforgeryTokenAsync());

        return await _httpClient.SendAsync(request);
    }

    // The antiforgery token endpoint already exists in StudentsController.
    private async Task<string> GetAntiforgeryTokenAsync()
    {
        var result = await _httpClient
            .GetFromJsonAsync<AntiforgeryResponse>(
                "api/antiforgery-token");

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
                throw new KeyNotFoundException("Notification not found.");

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

    private sealed class AntiforgeryResponse
    {
        public string? Token { get; set; }
    }

    private sealed class ProblemResponse
    {
        public string? Detail { get; set; }
    }
}