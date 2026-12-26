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

    public async Task<QuizRemarkResult?> RemarkAsync(int quizId, bool apply)
    {
        using var response = await _httpClient.PostAsync(
            $"api/quizzes/{quizId}/attempts/remark?apply={(apply ? "true" : "false")}",
            null);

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

        return await response.Content.ReadFromJsonAsync<QuizRemarkResult>()
            ?? throw new InvalidOperationException(
                "The server returned an empty response.");
    }

    public async Task<QuizRecordingView?> GetRecordingAsync(int attemptId)
    {
        using var response = await _httpClient.GetAsync(
            $"api/attempts/{attemptId}/recording");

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

        return await response.Content.ReadFromJsonAsync<QuizRecordingView>()
            ?? throw new InvalidOperationException(
                "The server returned an empty response.");
    }
}