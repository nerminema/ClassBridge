using System.Net;
using System.Net.Http.Json;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public sealed class HttpQuizAttemptGateway : IQuizAttemptGateway
{
    private readonly HttpClient _httpClient;

    public HttpQuizAttemptGateway(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<QuizAttemptsResponse?> GetAttemptsAsync(int quizId)
    {
        using var response = await _httpClient.GetAsync(
            $"api/quizzes/{quizId}/attempts");

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        if (response.StatusCode is HttpStatusCode.Unauthorized
            or HttpStatusCode.Forbidden)
        {
            throw new UnauthorizedAccessException();
        }

        response.EnsureSuccessStatusCode();

        return await response.Content
            .ReadFromJsonAsync<QuizAttemptsResponse>()
            ?? throw new InvalidOperationException(
                "The server returned an empty response.");
    }
}