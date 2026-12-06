using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public sealed class HttpQuizGateway : IQuizGateway
{
    private const string CsrfHeaderName = "X-CSRF-TOKEN";

    private readonly HttpClient _httpClient;

    public HttpQuizGateway(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<QuizListResponse> GetQuizzesAsync(
        string? search,
        QuizStatus? status,
        int page = 1,
        int? groupId = null)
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

        if (groupId is > 0)
        {
            url += $"&groupId={groupId}";
        }

        using var response = await _httpClient.GetAsync(url);

        await EnsureSuccessAsync(response);

        return await response.Content
            .ReadFromJsonAsync<QuizListResponse>()
            ?? throw new InvalidOperationException(
                "The server returned an empty response.");
    }

    public async Task<QuizDetails?> GetQuizAsync(int id)
    {
        using var response =
            await _httpClient.GetAsync($"api/quizzes/{id}");

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response);

        return await response.Content
            .ReadFromJsonAsync<QuizDetails>()
            ?? throw new InvalidOperationException(
                "The server returned an empty response.");
    }

    public async Task<QuizDetails> CreateQuizAsync(
        SaveQuizRequest request)
    {
        using var response = await SendWithTokenAsync(
            HttpMethod.Post,
            "api/quizzes",
            request);

        await EnsureSuccessAsync(response);

        return await response.Content
            .ReadFromJsonAsync<QuizDetails>()
            ?? throw new InvalidOperationException(
                "The server returned an empty response.");
    }

    public async Task<QuizDetails?> UpdateQuizAsync(
        int id,
        SaveQuizRequest request)
    {
        using var response = await SendWithTokenAsync(
            HttpMethod.Put,
            $"api/quizzes/{id}",
            request);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response);

        return await response.Content
            .ReadFromJsonAsync<QuizDetails>()
            ?? throw new InvalidOperationException(
                "The server returned an empty response.");
    }

    private async Task<HttpResponseMessage> SendWithTokenAsync(
        HttpMethod method,
        string url,
        SaveQuizRequest body)
    {
        var token = await GetAntiforgeryTokenAsync();

        using var message = new HttpRequestMessage(method, url)
        {
            Content = JsonContent.Create(body)
        };

        message.Headers.Add(CsrfHeaderName, token);

        return await _httpClient.SendAsync(message);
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