using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Client.Services;

public sealed class HttpStudentWorkGateway : IStudentWorkGateway
{
    private readonly HttpClient _httpClient;

    public HttpStudentWorkGateway(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<StudentProgressResponse> GetProgressAsync()
    {
        return await GetOptionalAsync<StudentProgressResponse>("api/student/progress")
            ?? new StudentProgressResponse();
    }

    public Task<StudentLessonView?> GetLessonAsync(int lessonId)
    {
        return GetOptionalAsync<StudentLessonView>(
            $"api/student/lessons/{lessonId}");
    }

    public Task<StudentHomeworkView?> GetHomeworkAsync(int assignmentId)
    {
        return GetOptionalAsync<StudentHomeworkView>(
            $"api/student/homework/{assignmentId}");
    }

    public async Task<StudentHomeworkView> SubmitHomeworkAsync(
        int assignmentId,
        SubmitHomeworkRequest request,
        IReadOnlyList<HomeworkUpload> uploads)
    {
        using var form = new MultipartFormDataContent();

        form.Add(
            new StringContent(request.ResponseText ?? string.Empty),
            "responseText");

        foreach (var id in request.KeepFileIds)
        {
            form.Add(new StringContent(id.ToString()), "keepFileIds");
        }

        foreach (var upload in uploads)
        {
            form.Add(
                new StreamContent(upload.Content),
                "files",
                upload.FileName);
        }

        using var message = new HttpRequestMessage(
            HttpMethod.Post,
            $"api/student/homework/{assignmentId}/submission")
        {
            Content = form
        };

        message.Headers.Add("X-CSRF-TOKEN", await GetAntiforgeryTokenAsync());

        using var response = await _httpClient.SendAsync(message);

        await EnsureSuccessAsync(response);

        return await response.Content.ReadFromJsonAsync<StudentHomeworkView>()
            ?? throw new InvalidOperationException(
                "The server returned an empty response.");
    }

    public Task<StudentQuizView?> GetQuizAsync(int quizId)
    {
        return GetOptionalAsync<StudentQuizView>(
            $"api/student/quizzes/{quizId}");
    }

    public Task<StudentAttemptView> StartAttemptAsync(int quizId)
    {
        return SendAsync<StudentAttemptView>(
            HttpMethod.Post,
            $"api/student/quizzes/{quizId}/attempts",
            null);
    }

    public Task<StudentAttemptView?> GetAttemptAsync(int attemptId)
    {
        return GetOptionalAsync<StudentAttemptView>(
            $"api/student/attempts/{attemptId}");
    }

    public async Task SaveAnswersAsync(
        int attemptId,
        SaveAttemptAnswersRequest request)
    {
        using var response = await SendRawAsync(
            HttpMethod.Put,
            $"api/student/attempts/{attemptId}/answers",
            request);
    }

    public Task<StudentAttemptSummary> SubmitAttemptAsync(
        int attemptId,
        SaveAttemptAnswersRequest request)
    {
        return SendAsync<StudentAttemptSummary>(
            HttpMethod.Post,
            $"api/student/attempts/{attemptId}/submit",
            request);
    }

    public Task<QuizAwayState> ReportAwayAsync(
        int attemptId,
        QuizAwayReport report)
    {
        return SendAsync<QuizAwayState>(
            HttpMethod.Post,
            $"api/student/attempts/{attemptId}/away",
            report);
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

    // The endpoint that is open to every signed-in user, students included.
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
                throw new KeyNotFoundException("Not found.");

            case HttpStatusCode.RequestEntityTooLarge:
                throw new ValidationException(
                    "The files are too large. Each file must be 10 MB or smaller.");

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
