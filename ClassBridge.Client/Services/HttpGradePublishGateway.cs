using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public sealed class HttpGradePublishGateway : IGradePublishGateway
{
    private readonly HttpClient _http;

    public HttpGradePublishGateway(HttpClient http) => _http = http;

    public async Task PublishAsync(PublishGradesRequest request)
    {
        var token = await _http.GetFromJsonAsync<JsonElement>("api/quizzes/antiforgery-token");

        using var message = new HttpRequestMessage(HttpMethod.Post, "api/grade-publication")
        {
            Content = JsonContent.Create(request)
        };

        message.Headers.Add("X-CSRF-TOKEN", token.GetProperty("token").GetString());

        using var response = await _http.SendAsync(message);

        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            throw new UnauthorizedAccessException();
        }

        if (response.StatusCode == HttpStatusCode.BadRequest)
        {
            throw new ValidationException("Some grades cannot be published. Reload the page.");
        }

        response.EnsureSuccessStatusCode();
    }
}