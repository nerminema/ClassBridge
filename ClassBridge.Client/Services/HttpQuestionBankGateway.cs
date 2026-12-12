using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public sealed class HttpQuestionBankGateway : IQuestionBankGateway
{
    private const string CsrfHeaderName = "X-CSRF-TOKEN";

    private readonly HttpClient _httpClient;

    public HttpQuestionBankGateway(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<QuestionBankResponse?> GetBankAsync(
        int lessonId,
        QuestionType? type = null)
    {
        var url = BaseUrl(lessonId);

        if (type is { } selected)
        {
            url += $"?type={selected}";
        }

        using var response = await _httpClient.GetAsync(url);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response);

        return await ReadAsync<QuestionBankResponse>(response);
    }

    public async Task<BankItemDetails?> GetItemAsync(
        int lessonId,
        int itemId)
    {
        using var response = await _httpClient.GetAsync(
            $"{BaseUrl(lessonId)}/{itemId}");

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response);

        return await ReadAsync<BankItemDetails>(response);
    }

    public async Task<BankItemDetails?> CreateItemAsync(
        int lessonId,
        SaveQuestionRequest request)
    {
        using var response = await SendWithTokenAsync(
            HttpMethod.Post,
            BaseUrl(lessonId),
            request);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response);

        return await ReadAsync<BankItemDetails>(response);
    }

    public async Task<BankItemDetails?> UpdateItemAsync(
        int lessonId,
        int itemId,
        SaveQuestionRequest request)
    {
        using var response = await SendWithTokenAsync(
            HttpMethod.Put,
            $"{BaseUrl(lessonId)}/{itemId}",
            request);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response);

        return await ReadAsync<BankItemDetails>(response);
    }

    public async Task<bool> DeleteItemAsync(int lessonId, int itemId)
    {
        using var response = await SendWithTokenAsync(
            HttpMethod.Delete,
            $"{BaseUrl(lessonId)}/{itemId}",
            null);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }

        await EnsureSuccessAsync(response);

        return true;
    }

    private static string BaseUrl(int lessonId)
    {
        return $"api/lessons/{lessonId}/bank";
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