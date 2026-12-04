using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public sealed class HttpNotificationDeliveryGateway
    : INotificationDeliveryGateway
{
    private readonly HttpClient _httpClient;

    public HttpNotificationDeliveryGateway(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<NotificationDeliveryListResponse> GetDeliveriesAsync(
        DeliveryStatus? status,
        int page = 1)
    {
        var url = $"api/notification-deliveries?page={page}";

        if (status is { } value)
        {
            url += $"&status={value}";
        }

        using var response = await _httpClient.GetAsync(url);
        await EnsureSuccessAsync(response);

        return await response.Content
            .ReadFromJsonAsync<NotificationDeliveryListResponse>()
            ?? throw new InvalidOperationException(
                "The server returned an empty response.");
    }

    public async Task<NotificationDeliveryItem> RetryAsync(int id)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"api/notification-deliveries/{id}/retry");

        request.Headers.Add("X-CSRF-TOKEN", await GetAntiforgeryTokenAsync());

        using var response = await _httpClient.SendAsync(request);
        await EnsureSuccessAsync(response);

        return await response.Content
            .ReadFromJsonAsync<NotificationDeliveryItem>()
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
                throw new KeyNotFoundException("Delivery not found.");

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