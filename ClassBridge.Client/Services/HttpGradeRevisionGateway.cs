using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public sealed class HttpGradeRevisionGateway : IGradeRevisionGateway
{
    private readonly HttpClient _http;

    public HttpGradeRevisionGateway(HttpClient http) => _http = http;

    public async Task<List<GradeRevisionItem>> GetAsync(string type, int recordId) =>
        await _http.GetFromJsonAsync<List<GradeRevisionItem>>(
            $"api/grade-revisions/{type}/{recordId}") ?? [];

    public async Task ReviseAsync(string type, int recordId, ReviseGradeRequest request)
    {
        var token = await _http.GetFromJsonAsync<JsonElement>("api/quizzes/antiforgery-token");

        using var message = new HttpRequestMessage(
            HttpMethod.Post, $"api/grade-revisions/{type}/{recordId}")
        {
            Content = JsonContent.Create(request)
        };

        message.Headers.Add("X-CSRF-TOKEN", token.GetProperty("token").GetString());

        using var response = await _http.SendAsync(message);

        if (response.StatusCode == HttpStatusCode.BadRequest)
        {
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();

            throw new ValidationException(
                problem.TryGetProperty("detail", out var detail)
                    ? detail.GetString()
                    : "The revision is not valid.");
        }

        response.EnsureSuccessStatusCode();
    }
}