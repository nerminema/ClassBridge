using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public sealed class HttpAttemptReviewGateway : IAttemptReviewGateway
{
    private readonly HttpClient _http;

    public HttpAttemptReviewGateway(HttpClient http) => _http = http;

    public async Task<AttemptReviewDetails?> GetAsync(int attemptId)
    {
        using var response = await _http.GetAsync($"api/attempts/{attemptId}/review");

        return await ReadAsync(response);
    }

    public async Task<AttemptReviewDetails?> SaveAsync(int attemptId, SaveMarksRequest request)
    {
        var token = await _http.GetFromJsonAsync<JsonElement>("api/quizzes/antiforgery-token");

        using var message = new HttpRequestMessage(HttpMethod.Put, $"api/attempts/{attemptId}/review")
        {
            Content = JsonContent.Create(request)
        };

        message.Headers.Add("X-CSRF-TOKEN", token.GetProperty("token").GetString());

        using var response = await _http.SendAsync(message);

        return await ReadAsync(response);
    }

    private static async Task<AttemptReviewDetails?> ReadAsync(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            throw new UnauthorizedAccessException();
        }

        if (response.StatusCode == HttpStatusCode.BadRequest)
        {
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();

            throw new ValidationException(
                problem.TryGetProperty("detail", out var detail)
                    ? detail.GetString()
                    : "The marks are not valid.");
        }

        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<AttemptReviewDetails>();
    }
}