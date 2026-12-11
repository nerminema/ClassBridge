using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public class HttpMessagingLimitGateway : IMessagingLimitGateway
{
    private readonly HttpClient _http;

    public HttpMessagingLimitGateway(HttpClient http)
    {
        _http = http;
    }

    public async Task<MessagingLimitSettings> GetSettingsAsync(
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync("api/messaging-limits", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);

        return await response.Content.ReadFromJsonAsync<MessagingLimitSettings>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("The server returned an empty response.");
    }

    public Task SetDefaultAsync(int dailyLimit, CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Put,
            "api/messaging-limits/default",
            new UpdateDefaultLimitRequest { DailyLimit = dailyLimit },
            cancellationToken);

    public Task SetUserLimitAsync(
        string userId, int dailyLimit, CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Put,
            $"api/messaging-limits/users/{Uri.EscapeDataString(userId)}",
            new SetUserLimitRequest { DailyLimit = dailyLimit },
            cancellationToken);

    public Task RemoveUserLimitAsync(
        string userId, CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Delete,
            $"api/messaging-limits/users/{Uri.EscapeDataString(userId)}",
            null,
            cancellationToken);

    private async Task SendAsync(
        HttpMethod method, string url, object? body, CancellationToken cancellationToken)
    {
        var tokenResponse = await _http.GetFromJsonAsync<TokenResponse>(
            "api/antiforgery-token", cancellationToken);

        using var message = new HttpRequestMessage(method, url);

        if (body is not null)
        {
            message.Content = JsonContent.Create(body);
        }

        message.Headers.Add("X-CSRF-TOKEN", tokenResponse?.Token ?? string.Empty);

        using var response = await _http.SendAsync(message, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    private static async Task EnsureSuccessAsync(
        HttpResponseMessage response, CancellationToken cancellationToken)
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
                throw new KeyNotFoundException();
            case HttpStatusCode.BadRequest:
                throw new ValidationException(await ReadDetailAsync(response, cancellationToken));
            default:
                throw new InvalidOperationException("The request failed. Please try again.");
        }
    }

    private static async Task<string> ReadDetailAsync(
        HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            using var document = JsonDocument.Parse(text);

            if (document.RootElement.TryGetProperty("detail", out var detail) &&
                detail.ValueKind == JsonValueKind.String)
            {
                return detail.GetString() ?? "The request is not valid.";
            }
        }
        catch (JsonException)
        {
        }

        return "The request is not valid.";
    }

    private sealed class TokenResponse
    {
        public string? Token { get; set; }
    }
}