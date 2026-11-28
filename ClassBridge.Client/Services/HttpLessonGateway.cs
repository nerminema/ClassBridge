using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public sealed class HttpLessonGateway : ILessonGateway
{
    private readonly HttpClient _httpClient;

    public HttpLessonGateway(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<LessonListResponse> GetLessonsAsync(
        string? search,
        int? groupId,
        int page = 1)
    {
        var url = $"api/lessons?page={page}";

        if (!string.IsNullOrWhiteSpace(search))
        {
            url += $"&search={Uri.EscapeDataString(search.Trim())}";
        }

        if (groupId is > 0)
        {
            url += $"&groupId={groupId}";
        }

        using var response = await _httpClient.GetAsync(url);
        await EnsureSuccessAsync(response);

        return await response.Content
            .ReadFromJsonAsync<LessonListResponse>()
            ?? throw new InvalidOperationException(
                "The server returned an empty response.");
    }

    public async Task<LessonListItem?> GetLessonAsync(int id)
    {
        using var response = await _httpClient.GetAsync($"api/lessons/{id}");

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response);

        return await response.Content.ReadFromJsonAsync<LessonListItem>();
    }

    public Task<LessonListItem> CreateLessonAsync(SaveLessonRequest request)
    {
        return SendAsync(HttpMethod.Post, "api/lessons", request);
    }

    public Task<LessonListItem> UpdateLessonAsync(
        int id,
        SaveLessonRequest request)
    {
        return SendAsync(HttpMethod.Put, $"api/lessons/{id}", request);
    }

    private async Task<LessonListItem> SendAsync(
        HttpMethod method,
        string url,
        object body)
    {
        using var request = new HttpRequestMessage(method, url);

        request.Headers.Add("X-CSRF-TOKEN", await GetAntiforgeryTokenAsync());
        request.Content = JsonContent.Create(body);

        using var response = await _httpClient.SendAsync(request);
        await EnsureSuccessAsync(response);

        return await response.Content.ReadFromJsonAsync<LessonListItem>()
            ?? throw new InvalidOperationException(
                "The server returned an empty response.");
    }

    // The antiforgery token endpoint already exists in StudentsController.
    private async Task<string> GetAntiforgeryTokenAsync()
    {
        var result = await _httpClient
            .GetFromJsonAsync<AntiforgeryResponse>(
                "api/students/antiforgery-token");

        return result?.Token
            ?? throw new InvalidOperationException(
                "Could not get the antiforgery token.");
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        switch (response.StatusCode)
        {
            case HttpStatusCode.Unauthorized:
            case HttpStatusCode.Forbidden:
                throw new UnauthorizedAccessException();

            case HttpStatusCode.NotFound:
                throw new KeyNotFoundException("Lesson not found.");

            case HttpStatusCode.BadRequest:
                ProblemResponse? problem = null;

                try
                {
                    problem = await response.Content
                        .ReadFromJsonAsync<ProblemResponse>();
                }
                catch
                {
                    // Fall back to the generic message below.
                }

                throw new ValidationException(
                    problem?.Detail ?? "The request is not valid.");

            default:
                response.EnsureSuccessStatusCode();
                break;
        }
    }

    private sealed class AntiforgeryResponse
    {
        public string? Token { get; set; }
    }

    private sealed class ProblemResponse
    {
        public string? Detail { get; set; }
    }
}