using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public sealed class HttpGroupGateway : IGroupGateway
{
    private readonly HttpClient _httpClient;

    public HttpGroupGateway(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public Task<List<GroupCard>> GetMyGroupsAsync()
    {
        return GetRequiredAsync<List<GroupCard>>("api/groups");
    }

    public Task<List<GroupOption>> GetOptionsAsync()
    {
        return GetRequiredAsync<List<GroupOption>>("api/groups/options");
    }

    public Task<GroupDetails> CreateGroupAsync(SaveGroupRequest request)
    {
        return SendAsync<GroupDetails>(HttpMethod.Post, "api/groups", request);
    }

    public Task<GroupDetails?> GetGroupAsync(int id)
    {
        return GetOptionalAsync<GroupDetails>($"api/groups/{id}");
    }

    public Task<GroupDetails> UpdateGroupAsync(int id, SaveGroupRequest request)
    {
        return SendAsync<GroupDetails>(HttpMethod.Put, $"api/groups/{id}", request);
    }

    public Task<GroupDetails> SetArchivedAsync(int id, bool archived)
    {
        var url = archived
            ? $"api/groups/{id}/archive"
            : $"api/groups/{id}/restore";

        return SendAsync<GroupDetails>(HttpMethod.Post, url, null);
    }

    public Task<GroupDetails> CopyGroupAsync(int id, CopyGroupRequest request)
    {
        return SendAsync<GroupDetails>(HttpMethod.Post, $"api/groups/{id}/copy", request);
    }

    public Task<List<GroupMemberItem>> GetMembersAsync(
        int groupId,
        string? filter,
        string? search)
    {
        var url = $"api/groups/{groupId}/members?filter={Uri.EscapeDataString(filter ?? "all")}";

        if (!string.IsNullOrWhiteSpace(search))
        {
            url += $"&search={Uri.EscapeDataString(search.Trim())}";
        }

        return GetRequiredAsync<List<GroupMemberItem>>(url);
    }

    public Task<List<GroupCandidate>> GetCandidatesAsync(int groupId)
    {
        return GetRequiredAsync<List<GroupCandidate>>(
            $"api/groups/{groupId}/candidates");
    }

    public async Task AddMemberAsync(int groupId, AddGroupMemberRequest request)
    {
        using var response = await SendRawAsync(
            HttpMethod.Post,
            $"api/groups/{groupId}/members",
            request);
    }

    public async Task RecordCashAsync(int groupId, string studentUserId, decimal amountEgp)
    {
        using var response = await SendRawAsync(
            HttpMethod.Post,
            $"api/groups/{groupId}/members/{Uri.EscapeDataString(studentUserId)}/cash",
            new CashPaymentRequest { AmountEgp = amountEgp });
    }

    public async Task RemoveCashAsync(int groupId, string studentUserId)
    {
        using var response = await SendRawAsync(
            HttpMethod.Delete,
            $"api/groups/{groupId}/members/{Uri.EscapeDataString(studentUserId)}/cash",
            null);
    }

    public async Task ApplyActionAsync(
        int groupId,
        string userId,
        GroupMemberAction action)
    {
        using var response = await SendRawAsync(
            HttpMethod.Post,
            $"api/groups/{groupId}/members/{Uri.EscapeDataString(userId)}/{action}",
            null);
    }

    public async Task<List<GroupOption>> GetTransferTargetsAsync(int groupId)
    {
        return await GetOptionalAsync<List<GroupOption>>(
                   $"api/groups/{groupId}/transfer-targets")
               ?? [];
    }

    public async Task TransferStudentAsync(
        int groupId,
        string studentUserId,
        TransferMemberRequest request)
    {
        using var response = await SendRawAsync(
            HttpMethod.Post,
            $"api/groups/{groupId}/members/{Uri.EscapeDataString(studentUserId)}/transfer",
            request);
    }

    public Task<ClassroomResponse?> GetClassroomAsync(int groupId)
    {
        return GetOptionalAsync<ClassroomResponse>(
            $"api/groups/{groupId}/classroom");
    }

    public Task<GroupJoinInfo?> GetJoinInfoAsync(string token)
    {
        return GetOptionalAsync<GroupJoinInfo>(
            $"api/groups/join/{Uri.EscapeDataString(token)}");
    }

    public Task<GroupJoinResult> JoinAsync(string token)
    {
        return SendAsync<GroupJoinResult>(
            HttpMethod.Post,
            $"api/groups/join/{Uri.EscapeDataString(token)}",
            null);
    }

    public Task<GroupJoinResult> RenewAsync(int groupId)
    {
        return SendAsync<GroupJoinResult>(
            HttpMethod.Post,
            $"api/groups/{groupId}/renew",
            null);
    }

    public Task<LessonPurchaseResult> BuyLessonAsync(int lessonId)
    {
        return SendAsync<LessonPurchaseResult>(
            HttpMethod.Post,
            $"api/groups/lessons/{lessonId}/buy",
            null);
    }

    public Task<PublishQuizResultsResult> PublishQuizResultsAsync(
        int groupId,
        int quizId)
    {
        return SendAsync<PublishQuizResultsResult>(
            HttpMethod.Post,
            $"api/groups/{groupId}/quizzes/{quizId}/publish-results",
            null);
    }

    public Task<GroupDetails> RegenerateJoinLinkAsync(int groupId)
    {
        return SendAsync<GroupDetails>(
            HttpMethod.Post,
            $"api/groups/{groupId}/join-link/regenerate",
            null);
    }

    public Task<GroupEarnings> GetEarningsAsync(int groupId)
    {
        return GetRequiredAsync<GroupEarnings>(
            $"api/groups/{groupId}/earnings");
    }

    private async Task<T> GetRequiredAsync<T>(string url)
    {
        using var response = await _httpClient.GetAsync(url);
        await EnsureSuccessAsync(response);

        return await response.Content.ReadFromJsonAsync<T>()
            ?? throw new InvalidOperationException(
                "The server returned an empty response.");
    }

    private async Task<T?> GetOptionalAsync<T>(string url)
        where T : class
    {
        using var response = await _httpClient.GetAsync(url);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response);

        return await response.Content.ReadFromJsonAsync<T>();
    }

    private async Task<T> SendAsync<T>(
        HttpMethod method,
        string url,
        object? body)
    {
        using var response = await SendRawAsync(method, url, body);

        return await response.Content.ReadFromJsonAsync<T>()
            ?? throw new InvalidOperationException(
                "The server returned an empty response.");
    }

    // Throws for any unsuccessful response; the caller disposes it.
    private async Task<HttpResponseMessage> SendRawAsync(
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

        var response = await _httpClient.SendAsync(request);

        try
        {
            await EnsureSuccessAsync(response);
        }
        catch
        {
            response.Dispose();
            throw;
        }

        return response;
    }

    // Students and assistants use groups too, so use the endpoint that
    // is open to every signed-in user.
    private async Task<string> GetAntiforgeryTokenAsync()
    {
        var result = await _httpClient
            .GetFromJsonAsync<AntiforgeryResponse>("api/antiforgery-token");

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
                throw new KeyNotFoundException("Group not found.");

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
