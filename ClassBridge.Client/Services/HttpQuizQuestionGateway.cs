using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public sealed class HttpQuizQuestionGateway : IQuizQuestionGateway
{
    private const string CsrfHeaderName = "X-CSRF-TOKEN";

    private readonly HttpClient _httpClient;

    public HttpQuizQuestionGateway(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<QuizQuestionsResponse?> GetQuestionsAsync(int quizId)
    {
        using var response = await _httpClient.GetAsync(BaseUrl(quizId));

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response);

        return await ReadAsync<QuizQuestionsResponse>(response);
    }

    public async Task<QuestionDetails?> GetQuestionAsync(
        int quizId,
        int questionId)
    {
        using var response = await _httpClient.GetAsync(
            $"{BaseUrl(quizId)}/{questionId}");

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response);

        return await ReadAsync<QuestionDetails>(response);
    }

    public async Task<QuestionDetails?> CreateQuestionAsync(
        int quizId,
        SaveQuestionRequest request)
    {
        using var response = await SendWithTokenAsync(
            HttpMethod.Post,
            BaseUrl(quizId),
            request);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response);

        return await ReadAsync<QuestionDetails>(response);
    }

    public async Task<QuestionDetails?> UpdateQuestionAsync(
        int quizId,
        int questionId,
        SaveQuestionRequest request)
    {
        using var response = await SendWithTokenAsync(
            HttpMethod.Put,
            $"{BaseUrl(quizId)}/{questionId}",
            request);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response);

        return await ReadAsync<QuestionDetails>(response);
    }

    public async Task<bool> DeleteQuestionAsync(int quizId, int questionId)
    {
        using var response = await SendWithTokenAsync(
            HttpMethod.Delete,
            $"{BaseUrl(quizId)}/{questionId}",
            null);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }

        await EnsureSuccessAsync(response);

        return true;
    }

    public async Task<QuizQuestionsResponse?> MoveQuestionAsync(
        int quizId,
        int questionId,
        bool up)
    {
        var direction = up ? "true" : "false";

        using var response = await SendWithTokenAsync(
            HttpMethod.Post,
            $"{BaseUrl(quizId)}/{questionId}/move?up={direction}",
            null);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response);

        return await ReadAsync<QuizQuestionsResponse>(response);
    }

    public async Task<List<BankLessonOption>> GetBankLessonsAsync(int? quizId)
    {
        using var response = await _httpClient.GetAsync(
            quizId is { } id
                ? $"api/quizzes/bank-lessons?quizId={id}"
                : "api/quizzes/bank-lessons");

        await EnsureSuccessAsync(response);

        return await ReadAsync<List<BankLessonOption>>(response);
    }

    public async Task<QuizQuestionsResponse?> AddFromBankAsync(
        int quizId,
        AddBankQuestionsRequest request)
    {
        using var response = await SendWithTokenAsync(
            HttpMethod.Post,
            $"{BaseUrl(quizId)}/from-bank",
            request);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response);

        return await ReadAsync<QuizQuestionsResponse>(response);
    }

    public async Task<List<MissedQuestion>> GetMostMissedAsync(int take)
    {
        using var response = await _httpClient.GetAsync(
            $"api/quizzes/missed-questions?take={take}");

        await EnsureSuccessAsync(response);

        return await ReadAsync<List<MissedQuestion>>(response);
    }

    private static string BaseUrl(int quizId)
    {
        return $"api/quizzes/{quizId}/questions";
    }

    private async Task<HttpResponseMessage> SendWithTokenAsync(
        HttpMethod method,
        string url,
        object? body)
    {
        var token = await GetAntiforgeryTokenAsync();

        using var message = new HttpRequestMessage(method, url);

        if (body is not null)
        {
            message.Content = JsonContent.Create(body, body.GetType());
        }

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

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        return await response.Content.ReadFromJsonAsync<T>()
            ?? throw new InvalidOperationException(
                "The server returned an empty response.");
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
                detail ?? "The question data is not valid.");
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