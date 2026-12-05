using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public sealed class HttpComplaintGateway : IComplaintGateway
{
    private const string Url = "api/complaints";

    private readonly HttpClient _httpClient;

    public HttpComplaintGateway(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<ComplaintListResponse> GetComplaintsAsync(
        ComplaintStatus? status,
        int page)
    {
        var query = $"{Url}?page={page}";

        if (status is not null)
        {
            query += $"&status={(int)status.Value}";
        }

        using var response = await _httpClient.GetAsync(query);
        await EnsureSuccessAsync(response);

        return await ReadAsync<ComplaintListResponse>(response);
    }

    public async Task<ComplaintDetails> GetComplaintAsync(int id)
    {
        using var response = await _httpClient.GetAsync($"{Url}/{id}");
        await EnsureSuccessAsync(response);

        return await ReadAsync<ComplaintDetails>(response);
    }

    public async Task<List<ConversationRecipient>> GetRecipientsAsync()
    {
        using var response = await _httpClient.GetAsync($"{Url}/recipients");
        await EnsureSuccessAsync(response);

        return await ReadAsync<List<ConversationRecipient>>(response);
    }

    public async Task<ComplaintDetails> SubmitComplaintAsync(
        SubmitComplaintRequest request)
    {
        using var response = await SendAsync(HttpMethod.Post, Url, request);
        await EnsureSuccessAsync(response);

        return await ReadAsync<ComplaintDetails>(response);
    }

    public async Task<ComplaintDetails> UpdateStatusAsync(
        int id,
        UpdateComplaintStatusRequest request)
    {
        using var response = await SendAsync(
            HttpMethod.Put, $"{Url}/{id}/status", request);
        await EnsureSuccessAsync(response);

        return await ReadAsync<ComplaintDetails>(response);
    }

    private async Task<HttpResponseMessage> SendAsync<T>(
        HttpMethod method,
        string url,
        T body)
    {
        using var message = new HttpRequestMessage(method, url);

        message.Headers.Add("X-CSRF-TOKEN", await GetAntiforgeryTokenAsync());
        message.Content = JsonContent.Create(body);

        return await _httpClient.SendAsync(message);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        return await response.Content.ReadFromJsonAsync<T>()
            ?? throw new InvalidOperationException(
                "The server returned an empty response.");
    }

    // The antiforgery token endpoint already exists in StudentsController.
    private async Task<string> GetAntiforgeryTokenAsync()
    {
        var result = await _httpClient
            .GetFromJsonAsync<AntiforgeryResponse>(
                "api/antiforgery-token");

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
                throw new KeyNotFoundException();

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