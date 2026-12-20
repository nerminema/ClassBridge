using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public sealed class HttpAssignmentGateway : IAssignmentGateway
{
    private const string CsrfHeaderName = "X-CSRF-TOKEN";

    private readonly HttpClient _httpClient;

    public HttpAssignmentGateway(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<AssignmentListResponse> GetAssignmentsAsync(
        string? search,
        int page = 1,
        int? groupId = null)
    {
        var url = $"api/assignments?page={page}";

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
            .ReadFromJsonAsync<AssignmentListResponse>()
            ?? throw new InvalidOperationException(
                "The server returned an empty response.");
    }

    public async Task<AssignmentDetails?> GetAssignmentAsync(int id)
    {
        using var response =
            await _httpClient.GetAsync($"api/assignments/{id}");

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response);

        return await response.Content
            .ReadFromJsonAsync<AssignmentDetails>()
            ?? throw new InvalidOperationException(
                "The server returned an empty response.");
    }

    public async Task<AssignmentDetails> CreateAssignmentAsync(
        SaveAssignmentRequest request)
    {
        using var response = await SendWithTokenAsync(
            HttpMethod.Post,
            "api/assignments",
            request);

        await EnsureSuccessAsync(response);

        return await response.Content
            .ReadFromJsonAsync<AssignmentDetails>()
            ?? throw new InvalidOperationException(
                "The server returned an empty response.");
    }

    public async Task<AssignmentDetails?> UpdateAssignmentAsync(
        int id,
        SaveAssignmentRequest request)
    {
        using var response = await SendWithTokenAsync(
            HttpMethod.Put,
            $"api/assignments/{id}",
            request);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response);

        return await response.Content
            .ReadFromJsonAsync<AssignmentDetails>()
            ?? throw new InvalidOperationException(
                "The server returned an empty response.");
    }

    public async Task<List<AssignmentMaterialItem>> GetAssignmentMaterialsAsync(
        int assignmentId)
    {
        using var response = await _httpClient.GetAsync(
            $"api/assignments/{assignmentId}/materials");

        await EnsureSuccessAsync(response);

        return await response.Content
            .ReadFromJsonAsync<List<AssignmentMaterialItem>>()
            ?? [];
    }

    public async Task<AssignmentMaterialItem> UploadAssignmentMaterialAsync(
        int assignmentId,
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
            $"api/assignments/{assignmentId}/materials");

        request.Headers.Add(CsrfHeaderName, await GetAntiforgeryTokenAsync());
        request.Content = form;

        using var response = await _httpClient.SendAsync(request);
        await EnsureSuccessAsync(response);

        return await response.Content.ReadFromJsonAsync<AssignmentMaterialItem>()
            ?? throw new InvalidOperationException(
                "The server returned an empty response.");
    }

    public async Task DeleteAssignmentMaterialAsync(int id)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Delete,
            $"api/assignment-materials/{id}");

        request.Headers.Add(CsrfHeaderName, await GetAntiforgeryTokenAsync());

        using var response = await _httpClient.SendAsync(request);
        await EnsureSuccessAsync(response);
    }

    private async Task<HttpResponseMessage> SendWithTokenAsync(
        HttpMethod method,
        string url,
        SaveAssignmentRequest body)
    {
        var token = await GetAntiforgeryTokenAsync();

        using var request = new HttpRequestMessage(method, url)
        {
            Content = JsonContent.Create(body)
        };

        request.Headers.Add(CsrfHeaderName, token);

        return await _httpClient.SendAsync(request);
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
                detail ?? "The assignment data is not valid.");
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