using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public class HttpAttendanceGateway : IAttendanceGateway
{
    private readonly HttpClient _http;

    public HttpAttendanceGateway(HttpClient http)
    {
        _http = http;
    }

    public Task<AttendanceClock> GetClockAsync() => GetAsync<AttendanceClock>("api/attendance/clock", default);

    public Task<List<GroupOption>> GetGroupsAsync(CancellationToken cancellationToken = default) =>
        GetAsync<List<GroupOption>>("api/attendance/groups", cancellationToken);

    public Task<List<AttendanceSessionItem>> GetSessionsAsync(
        DateTime? fromUtc, DateTime? toUtc, int? groupId,
        CancellationToken cancellationToken = default) =>
        GetAsync<List<AttendanceSessionItem>>(
            "api/attendance/sessions" + Query(("from", Date(fromUtc)), ("to", Date(toUtc)), ("groupId", groupId?.ToString())),
            cancellationToken);

    public Task<AttendanceRegister> GetRegisterAsync(
        int sessionId, CancellationToken cancellationToken = default) =>
        GetAsync<AttendanceRegister>(
            $"api/attendance/sessions/{sessionId}/register", cancellationToken);

    public Task<AttendanceRegister> SaveRegisterAsync(
        int sessionId, SaveAttendanceRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<AttendanceRegister>(
            HttpMethod.Put, $"api/attendance/sessions/{sessionId}/register",
            request, cancellationToken);

    public Task<AttendanceHistoryResponse> GetHistoryAsync(
        int? groupId, int? studentId, DateTime? fromUtc, DateTime? toUtc, int page,
        CancellationToken cancellationToken = default) =>
        GetAsync<AttendanceHistoryResponse>(
            "api/attendance/history" + Query(
                ("groupId", groupId?.ToString()),
                ("studentId", studentId?.ToString()),
                ("from", Date(fromUtc)),
                ("to", Date(toUtc)),
                ("page", page.ToString(CultureInfo.InvariantCulture))),
            cancellationToken);

    public Task<AttendanceHistoryItem> CorrectAsync(
        int recordId, CorrectAttendanceRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<AttendanceHistoryItem>(
            HttpMethod.Put, $"api/attendance/records/{recordId}",
            request, cancellationToken);

    public Task<List<AttendanceChangeItem>> GetChangesAsync(
        int recordId, CancellationToken cancellationToken = default) =>
        GetAsync<List<AttendanceChangeItem>>(
            $"api/attendance/records/{recordId}/changes", cancellationToken);

    public Task<AttendanceSummaryResponse> GetSummaryAsync(
        int? groupId, DateTime? fromUtc, DateTime? toUtc,
        CancellationToken cancellationToken = default) =>
        GetAsync<AttendanceSummaryResponse>(
            "api/attendance/summary" + Query(
                ("groupId", groupId?.ToString()),
                ("from", Date(fromUtc)),
                ("to", Date(toUtc))),
            cancellationToken);

    private static string? Date(DateTime? value) =>
        value?.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);

    private static string Query(params (string Key, string? Value)[] parts)
    {
        var items = parts
            .Where(p => !string.IsNullOrEmpty(p.Value))
            .Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value!)}")
            .ToList();

        return items.Count == 0 ? string.Empty : "?" + string.Join("&", items);
    }

    private async Task<T> GetAsync<T>(string url, CancellationToken cancellationToken)
    {
        using var response = await _http.GetAsync(url, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);

        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("The server returned an empty response.");
    }

    private async Task<T> SendAsync<T>(
        HttpMethod method, string url, object body, CancellationToken cancellationToken)
    {
        var tokenResponse = await _http.GetFromJsonAsync<TokenResponse>(
            "api/antiforgery-token", cancellationToken);

        using var message = new HttpRequestMessage(method, url)
        {
            Content = JsonContent.Create(body)
        };
        message.Headers.Add("X-CSRF-TOKEN", tokenResponse?.Token ?? string.Empty);

        using var response = await _http.SendAsync(message, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);

        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("The server returned an empty response.");
    }

    private static async Task EnsureSuccessAsync(
        HttpResponseMessage response, CancellationToken cancellationToken)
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
                throw new ValidationException(await ReadDetailAsync(response, cancellationToken));
            default:
                throw new InvalidOperationException("The request failed. Please try again.");
        }
    }

    private static async Task<string> ReadDetailAsync(
        HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            using var document = JsonDocument.Parse(text);

            if (document.RootElement.TryGetProperty("detail", out var detail) &&
                detail.ValueKind == JsonValueKind.String)
            {
                return detail.GetString() ?? "The request is not valid.";
            }
        }
        catch (JsonException)
        {
        }

        return "The request is not valid.";
    }

    private sealed class TokenResponse
    {
        public string? Token { get; set; }
    }
}