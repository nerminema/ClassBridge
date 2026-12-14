using System.Security.Claims;
using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace ClassBridge.Services;

public sealed class ServerQuizQuestionGateway : IQuizQuestionGateway
{
    private readonly QuizQuestionService _questionService;
    private readonly AuthenticationStateProvider _authenticationState;

    public ServerQuizQuestionGateway(
        QuizQuestionService questionService,
        AuthenticationStateProvider authenticationState)
    {
        _questionService = questionService;
        _authenticationState = authenticationState;
    }

    public async Task<QuizQuestionsResponse?> GetQuestionsAsync(int quizId)
    {
        var user = await GetUserAsync();

        return await _questionService.GetQuestionsAsync(user, quizId);
    }

    public async Task<QuestionDetails?> GetQuestionAsync(
        int quizId,
        int questionId)
    {
        var user = await GetUserAsync();

        return await _questionService.GetQuestionAsync(
            user,
            quizId,
            questionId);
    }

    public async Task<QuestionDetails?> CreateQuestionAsync(
        int quizId,
        SaveQuestionRequest request)
    {
        var user = await GetUserAsync();

        return await _questionService.CreateQuestionAsync(
            user,
            quizId,
            request);
    }

    public async Task<QuestionDetails?> UpdateQuestionAsync(
        int quizId,
        int questionId,
        SaveQuestionRequest request)
    {
        var user = await GetUserAsync();

        return await _questionService.UpdateQuestionAsync(
            user,
            quizId,
            questionId,
            request);
    }

    public async Task<bool> DeleteQuestionAsync(int quizId, int questionId)
    {
        var user = await GetUserAsync();

        return await _questionService.DeleteQuestionAsync(
            user,
            quizId,
            questionId);
    }

    public async Task<QuizQuestionsResponse?> MoveQuestionAsync(
        int quizId,
        int questionId,
        bool up)
    {
        var user = await GetUserAsync();

        return await _questionService.MoveQuestionAsync(
            user,
            quizId,
            questionId,
            up);
    }

    public async Task<List<BankLessonOption>> GetBankLessonsAsync(int? quizId)
    {
        var user = await GetUserAsync();

        return await _questionService.GetBankLessonsAsync(user, quizId);
    }

    public async Task<QuizQuestionsResponse?> AddFromBankAsync(
        int quizId,
        AddBankQuestionsRequest request)
    {
        var user = await GetUserAsync();

        return await _questionService.AddFromBankAsync(user, quizId, request);
    }

    public async Task<List<MissedQuestion>> GetMostMissedAsync(int take)
    {
        var user = await GetUserAsync();

        return await _questionService.GetMostMissedAsync(user, take);
    }

    private async Task<ClaimsPrincipal> GetUserAsync()
    {
        var state =
            await _authenticationState.GetAuthenticationStateAsync();

        return state.User;
    }
}