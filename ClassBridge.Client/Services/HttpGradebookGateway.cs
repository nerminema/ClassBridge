using System.Net;
using System.Net.Http.Json;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public sealed class HttpGradebookGateway : IGradebookGateway
{
    private readonly HttpClient _http;

    public HttpGradebookGateway(HttpClient http) => _http = http;

    public async Task<List<GradebookRow>> GetAsync()
    {
        using var response = await _http.GetAsync("api/gradebook");

        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            throw new UnauthorizedAccessException();
        }

        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<List<GradebookRow>>() ?? [];
    }
}