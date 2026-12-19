using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public sealed class HttpConversationGateway : IConversationGateway
{
    private const string Url = "api/conversations";

    private readonly HttpClient _httpClient;

    public HttpConversationGateway(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<ConversationListResponse> GetConversationsAsync()
    {
        using var response = await _httpClient.GetAsync(Url);
        await EnsureSuccessAsync(response);

        return await ReadAsync<ConversationListResponse>(response);
    }

    public async Task<ConversationDetails> GetConversationAsync(int id)
    {
        using var response = await _httpClient.GetAsync($"{Url}/{id}");
        await EnsureSuccessAsync(response);

        return await ReadAsync<ConversationDetails>(response);
    }

    public async Task<List<ConversationRecipient>> GetRecipientsAsync()
    {
        using var response = await _httpClient.GetAsync($"{Url}/recipients");
        await EnsureSuccessAsync(response);

        return await ReadAsync<List<ConversationRecipient>>(response);
    }

    public async Task<ConversationDetails> StartConversationAsync(
        StartConversationRequest request)
    {
        using var response = await PostAsync(Url, request);
        await EnsureSuccessAsync(response);

        return await ReadAsync<ConversationDetails>(response);
    }

    public async Task<List<FamilyStaffGroup>> GetFamilyStaffAsync()
    {
        using var response = await _httpClient.GetAsync($"{Url}/family-staff");
        await EnsureSuccessAsync(response);

        return await ReadAsync<List<FamilyStaffGroup>>(response);
    }

    public async Task<ConversationDetails> MessageStaffAsync(
        StartConversationRequest request)
    {
        using var response = await PostAsync($"{Url}/family-staff", request);
        await EnsureSuccessAsync(response);

        return await ReadAsync<ConversationDetails>(response);
    }

    public async Task<ConversationMessageItem> SendMessageAsync(
        int conversationId,
        SendMessageRequest request)
    {
        using var response = await PostAsync(
            $"{Url}/{conversationId}/messages", request);
        await EnsureSuccessAsync(response);

        return await ReadAsync<ConversationMessageItem>(response);
    }

    private async Task<HttpResponseMessage> PostAsync<T>(string url, T body)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, url);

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