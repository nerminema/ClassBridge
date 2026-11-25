using System.Net;
using System.Net.Http.Json;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public sealed class HttpStudentGateway : IStudentGateway
{
    private readonly HttpClient _httpClient;

    public HttpStudentGateway(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<StudentListResponse> GetStudentsAsync(
        string? search,
        int page = 1)
    {
        var url = $"api/students?page={page}";

        if (!string.IsNullOrWhiteSpace(search))
        {
            url += $"&search={Uri.EscapeDataString(search.Trim())}";
        }

        using var response = await _httpClient.GetAsync(url);

        if (response.StatusCode is HttpStatusCode.Unauthorized
            or HttpStatusCode.Forbidden)
        {
            throw new UnauthorizedAccessException();
        }

        response.EnsureSuccessStatusCode();

        return await response.Content
            .ReadFromJsonAsync<StudentListResponse>()
            ?? throw new InvalidOperationException(
                "The server returned an empty response.");
    }
}