using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public sealed class HttpAnnouncementGateway : IAnnouncementGateway
{
    private readonly HttpClient _httpClient;

    public HttpAnnouncementGateway(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<AnnouncementListResponse> GetAnnouncementsAsync(
        string? search,
        int? groupId,
        AnnouncementStatusFilter status,
        int page = 1)
    {
        var url = $"api/announcements?page={page}&status={status}";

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
            .ReadFromJsonAsync<AnnouncementListResponse>()
            ?? throw new InvalidOperationException(
                "The server returned an empty response.");
    }

    public async Task<AnnouncementItem?> GetAnnouncementAsync(int id)
    {
        using var response = await _httpClient.GetAsync(
            $"api/announcements/{id}");

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response);

        return await response.Content.ReadFromJsonAsync<AnnouncementItem>();
    }

    public Task<AnnouncementItem> CreateAnnouncementAsync(
        SaveAnnouncementRequest request)
    {
        return SendAsync(HttpMethod.Post, "api/announcements", request);
    }

    public Task<AnnouncementItem> UpdateAnnouncementAsync(
        int id,
        SaveAnnouncementRequest request)
    {
        return SendAsync(HttpMethod.Put, $"api/announcements/{id}", request);
    }

    public Task<AnnouncementItem> SetPublishedAsync(int id, bool isPublished)
    {
        var action = isPublished ? "publish" : "unpublish";

        return SendAsync(
            HttpMethod.Post,
            $"api/announcements/{id}/{action}",
            body: null);
    }

    public async Task DeleteAnnouncementAsync(int id)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Delete,
            $"api/announcements/{id}");

        request.Headers.Add("X-CSRF-TOKEN", await GetAntiforgeryTokenAsync());

        using var response = await _httpClient.SendAsync(request);
        await EnsureSuccessAsync(response);
    }

    private async Task<AnnouncementItem> SendAsync(
        HttpMethod method,
        string url,
        object? body)
    {
        using var request = new HttpRequestMessage(method, url);

        request.Headers.Add("X-CSRF-TOKEN", await GetAntiforgeryTokenAsync());

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        using var response = await _httpClient.SendAsync(request);
        await EnsureSuccessAsync(response);

        return await response.Content.ReadFromJsonAsync<AnnouncementItem>()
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
                throw new KeyNotFoundException("Announcement not found.");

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