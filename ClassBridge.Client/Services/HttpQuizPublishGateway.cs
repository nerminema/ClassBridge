using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public sealed class HttpQuizPublishGateway : IQuizPublishGateway
{
    private const string CsrfHeaderName = "X-CSRF-TOKEN";

    private readonly HttpClient _httpClient;

    public HttpQuizPublishGateway(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<QuizPreview?> GetPreviewAsync(int id)
    {
        using var response = await _httpClient.GetAsync(
            $"api/quizzes/{id}/preview");

        return await ReadPreviewAsync(response);
    }

    public async Task<QuizPreview?> SetPublishedAsync(int id, bool publish)
    {
        var token = await GetAntiforgeryTokenAsync();
        var action = publish ? "publish" : "unpublish";

        using var message = new HttpRequestMessage(
            HttpMethod.Post,
            $"api/quizzes/{id}/{action}");

        message.Headers.Add(CsrfHeaderName, token);

        using var response = await _httpClient.SendAsync(message);

        return await ReadPreviewAsync(response);
    }

    private static async Task<QuizPreview?> ReadPreviewAsync(
        HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response);

        return await response.Content.ReadFromJsonAsync<QuizPreview>()
            ?? throw new InvalidOperationException(
                "The server returned an empty response.");
    }

    private async Task<string> GetAntiforgeryTokenAsync()
    {
        using var response = await _httpClient.GetAsync(
            "api/quizzes/antiforgery-token");

        await EnsureSuccessAsync(response);

        var payload = await response.Content
            .ReadFromJsonAsync<AntiforgeryTokenResponse>();

        return payload?.Token
            ?? throw new InvalidOperationException(
                "The server did not return a security token.");
    }

    private static async Task EnsureSuccessAsync(
        HttpResponseMessage response)
    {
        if (response.StatusCode is HttpStatusCode.Unauthorized
            or HttpStatusCode.Forbidden)
        {
            throw new UnauthorizedAccessException();
        }

        if (response.StatusCode == HttpStatusCode.BadRequest)
        {
            var detail = await ReadProblemDetailAsync(response);

            throw new ValidationException(
                detail ?? "The quiz data is not valid.");
        }

        response.EnsureSuccessStatusCode();
    }

    private static async Task<string?> ReadProblemDetailAsync(
        HttpResponseMessage response)
    {
        try
        {
            var problem = await response.Content
                .ReadFromJsonAsync<ProblemResponse>();

            return problem?.Detail;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed class AntiforgeryTokenResponse
    {
        public string? Token { get; set; }
    }

    private sealed class ProblemResponse
    {
        public string? Detail { get; set; }
    }
}