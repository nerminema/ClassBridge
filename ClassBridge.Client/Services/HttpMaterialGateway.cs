using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public sealed class HttpMaterialGateway : IMaterialGateway
{
    private readonly HttpClient _httpClient;

    public HttpMaterialGateway(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<List<MaterialListItem>> GetMaterialsAsync(int lessonId)
    {
        using var response = await _httpClient.GetAsync(
            $"api/lessons/{lessonId}/materials");

        await EnsureSuccessAsync(response);

        return await response.Content
            .ReadFromJsonAsync<List<MaterialListItem>>()
            ?? [];
    }

    public async Task<MaterialListItem> UploadMaterialAsync(
        int lessonId,
        string? title,
        string fileName,
        Stream content)
    {
        using var form = new MultipartFormDataContent();

        if (!string.IsNullOrWhiteSpace(title))
        {
            form.Add(new StringContent(title.Trim()), "title");
        }

        form.Add(new StreamContent(content), "file", fileName);

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"api/lessons/{lessonId}/materials");

        request.Headers.Add("X-CSRF-TOKEN", await GetAntiforgeryTokenAsync());
        request.Content = form;

        using var response = await _httpClient.SendAsync(request);
        await EnsureSuccessAsync(response);

        return await response.Content.ReadFromJsonAsync<MaterialListItem>()
            ?? throw new InvalidOperationException(
                "The server returned an empty response.");
    }

    public async Task<MaterialListItem> UpdateMaterialAsync(
        int id,
        UpdateMaterialRequest request)
    {
        using var message = new HttpRequestMessage(
            HttpMethod.Put,
            $"api/materials/{id}");

        message.Headers.Add("X-CSRF-TOKEN", await GetAntiforgeryTokenAsync());
        message.Content = JsonContent.Create(request);

        using var response = await _httpClient.SendAsync(message);
        await EnsureSuccessAsync(response);

        return await response.Content.ReadFromJsonAsync<MaterialListItem>()
            ?? throw new InvalidOperationException(
                "The server returned an empty response.");
    }

    public async Task DeleteMaterialAsync(int id)
    {
        using var message = new HttpRequestMessage(
            HttpMethod.Delete,
            $"api/materials/{id}");

        message.Headers.Add("X-CSRF-TOKEN", await GetAntiforgeryTokenAsync());

        using var response = await _httpClient.SendAsync(message);
        await EnsureSuccessAsync(response);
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
                throw new KeyNotFoundException("Lesson or material not found.");

            case HttpStatusCode.RequestEntityTooLarge:
                throw new ValidationException(
                    "The server refused a file this large.");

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