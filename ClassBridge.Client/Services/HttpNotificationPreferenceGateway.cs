using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public sealed class HttpNotificationPreferenceGateway
    : INotificationPreferenceGateway
{
    private const string Url = "api/notification-preferences";

    private readonly HttpClient _httpClient;

    public HttpNotificationPreferenceGateway(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<List<NotificationPreferenceItem>> GetPreferencesAsync()
    {
        using var response = await _httpClient.GetAsync(Url);
        await EnsureSuccessAsync(response);

        return await response.Content
            .ReadFromJsonAsync<List<NotificationPreferenceItem>>()
            ?? throw new InvalidOperationException(
                "The server returned an empty response.");
    }

    public async Task<List<NotificationPreferenceItem>> SavePreferencesAsync(
        SaveNotificationPreferencesRequest request)
    {
        using var message = new HttpRequestMessage(HttpMethod.Put, Url);

        message.Headers.Add("X-CSRF-TOKEN", await GetAntiforgeryTokenAsync());
        message.Content = JsonContent.Create(request);

        using var response = await _httpClient.SendAsync(message);
        await EnsureSuccessAsync(response);

        return await response.Content
            .ReadFromJsonAsync<List<NotificationPreferenceItem>>()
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