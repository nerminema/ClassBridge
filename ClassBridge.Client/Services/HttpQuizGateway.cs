using System.Net;
using System.Net.Http.Json;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public sealed class HttpQuizGateway : IQuizGateway
{
    private readonly HttpClient _httpClient;

    public HttpQuizGateway(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<QuizListResponse> GetQuizzesAsync(
        string? search,
        QuizStatus? status,
        int page = 1)
    {
        var url = $"api/quizzes?page={page}";

        if (!string.IsNullOrWhiteSpace(search))
        {
            url += $"&search={Uri.EscapeDataString(search.Trim())}";
        }

        if (status is { } selected)
        {
            url += $"&status={selected}";
        }

        using var response = await _httpClient.GetAsync(url);

        if (response.StatusCode is HttpStatusCode.Unauthorized
            or HttpStatusCode.Forbidden)
        {
            throw new UnauthorizedAccessException();
        }

        response.EnsureSuccessStatusCode();

        return await response.Content
            .ReadFromJsonAsync<QuizListResponse>()
            ?? throw new InvalidOperationException(
                "The server returned an empty response.");
    }
}