using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

// Used while a page is prerendered or runs on the server: calls the
// service directly with the signed-in user, like the HTTP gateway would.
public sealed class ServerStudentWorkGateway : IStudentWorkGateway
{
    private readonly StudentWorkService _work;
    private readonly StudentProgressService _progress;
    private readonly AuthenticationStateProvider _authenticationState;

    public ServerStudentWorkGateway(
        StudentWorkService work,
        StudentProgressService progress,
        AuthenticationStateProvider authenticationState)
    {
        _work = work;
        _progress = progress;
        _authenticationState = authenticationState;
    }

    public async Task<StudentProgressResponse> GetProgressAsync()
    {
        return await _progress.GetAsync(await GetUserAsync());
    }

    public async Task<StudentLessonView?> GetLessonAsync(int lessonId)
    {
        return await _work.GetLessonAsync(await GetUserAsync(), lessonId);
    }

    public async Task<StudentHomeworkView?> GetHomeworkAsync(int assignmentId)
    {
        return await _work.GetHomeworkAsync(
            await GetUserAsync(),
            assignmentId);
    }

    public async Task<StudentHomeworkView> SubmitHomeworkAsync(
        int assignmentId,
        SubmitHomeworkRequest request,
        IReadOnlyList<HomeworkUpload> uploads)
    {
        return await _work.SubmitHomeworkAsync(
                await GetUserAsync(),
                assignmentId,
                request,
                uploads)
            ?? throw new KeyNotFoundException("Homework not found.");
    }

    public async Task<StudentQuizView?> GetQuizAsync(int quizId)
    {
        return await _work.GetQuizAsync(await GetUserAsync(), quizId);
    }

    public async Task<StudentAttemptView> StartAttemptAsync(int quizId)
    {
        return await _work.StartAttemptAsync(await GetUserAsync(), quizId)
            ?? throw new KeyNotFoundException("Quiz not found.");
    }

    public async Task<StudentAttemptView?> GetAttemptAsync(int attemptId)
    {
        return await _work.GetAttemptAsync(await GetUserAsync(), attemptId);
    }

    public async Task SaveAnswersAsync(
        int attemptId,
        SaveAttemptAnswersRequest request)
    {
        if (!await _work.SaveAnswersAsync(
                await GetUserAsync(),
                attemptId,
                request))
        {
            throw new KeyNotFoundException("Attempt not found.");
        }
    }

    public async Task<StudentAttemptSummary> SubmitAttemptAsync(
        int attemptId,
        SaveAttemptAnswersRequest request)
    {
        return await _work.SubmitAttemptAsync(
                await GetUserAsync(),
                attemptId,
                request)
            ?? throw new KeyNotFoundException("Attempt not found.");
    }

    public async Task<QuizAwayState> ReportAwayAsync(
        int attemptId,
        QuizAwayReport report)
    {
        return await _work.ReportAwayAsync(
                await GetUserAsync(),
                attemptId,
                report)
            ?? throw new KeyNotFoundException("Attempt not found.");
    }

    private async Task<ClaimsPrincipal> GetUserAsync()
    {
        var state =
            await _authenticationState.GetAuthenticationStateAsync();

        return state.User;
    }
}
