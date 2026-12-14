using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public sealed class HttpQuestionBankImportGateway
    : IQuestionBankImportGateway
{
    private const string CsrfHeaderName = "X-CSRF-TOKEN";

    private readonly HttpClient _httpClient;

    public HttpQuestionBankImportGateway(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<BankImportRequest?> ReadFileAsync(
        int lessonId,
        BankFileRequest file)
    {
        using var response = await SendWithTokenAsync(
            $"api/lessons/{lessonId}/bank/import/file",
            file);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response);

        return await ReadAsync<BankImportRequest>(response);
    }

    public async Task<BankImportPreview?> PreviewAsync(
        int lessonId,
        BankImportRequest request)
    {
        using var response = await SendWithTokenAsync(
            $"api/lessons/{lessonId}/bank/import/preview",
            request);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response);

        return await ReadAsync<BankImportPreview>(response);
    }

    public async Task<BankImportResult?> ImportAsync(
        int lessonId,
        BankImportRequest request)
    {
        using var response = await SendWithTokenAsync(
            $"api/lessons/{lessonId}/bank/import",
            request);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response);

        return await ReadAsync<BankImportResult>(response);
    }

    private async Task<HttpResponseMessage> SendWithTokenAsync<T>(
        string url,
        T body)
    {
        var token = await GetAntiforgeryTokenAsync();

        using var message = new HttpRequestMessage(HttpMethod.Post, url)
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
                detail ?? "The file is not valid.");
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