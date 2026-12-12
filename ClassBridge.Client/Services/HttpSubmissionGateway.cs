using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public sealed class HttpSubmissionGateway : ISubmissionGateway
{
    private const string CsrfHeaderName = "X-CSRF-TOKEN";

    private readonly HttpClient _httpClient;

    public HttpSubmissionGateway(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<AssignmentSubmissionsResponse?> GetSubmissionsAsync(
        int assignmentId)
    {
        using var response = await _httpClient.GetAsync(
            $"api/assignments/{assignmentId}/submissions");

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response);

        return await response.Content
            .ReadFromJsonAsync<AssignmentSubmissionsResponse>()
            ?? throw new InvalidOperationException(
                "The server returned an empty response.");
    }

    public async Task<SubmissionDetails?> GetSubmissionAsync(
        int assignmentId,
        int studentId)
    {
        using var response = await _httpClient.GetAsync(
            $"api/assignments/{assignmentId}/submissions/{studentId}");

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response);

        return await response.Content
            .ReadFromJsonAsync<SubmissionDetails>()
            ?? throw new InvalidOperationException(
                "The server returned an empty response.");
    }

    public async Task<SubmissionDetails?> GradeSubmissionAsync(
        int assignmentId,
        int studentId,
        GradeSubmissionRequest request)
    {
        var token = await GetAntiforgeryTokenAsync();

        using var message = new HttpRequestMessage(
            HttpMethod.Put,
            $"api/assignments/{assignmentId}/submissions/{studentId}/grade")
        {
            Content = JsonContent.Create(request)
        };

        message.Headers.Add(CsrfHeaderName, token);

        using var response = await _httpClient.SendAsync(message);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response);

        return await response.Content
            .ReadFromJsonAsync<SubmissionDetails>()
            ?? throw new InvalidOperationException(
                "The server returned an empty response.");
    }

    private async Task<string> GetAntiforgeryTokenAsync()
    {
        using var response = await _httpClient.GetAsync(
            "api/assignments/antiforgery-token");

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
                detail ?? "The submitted data is not valid.");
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