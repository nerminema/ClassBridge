using System.ComponentModel.DataAnnotations;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClassBridge.Controllers;

[ApiController]
[Route("api/quizzes/{quizId:int}/questions")]
[Authorize(Roles = AppRoles.Teacher)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class QuizQuestionsController : ControllerBase
{
    private readonly QuizQuestionService _questionService;

    public QuizQuestionsController(QuizQuestionService questionService)
    {
        _questionService = questionService;
    }

    [HttpGet]
    public async Task<ActionResult<QuizQuestionsResponse>> GetQuestions(
        int quizId)
    {
        try
        {
            var result = await _questionService.GetQuestionsAsync(
                User,
                quizId);

            return result is null ? NotFound() : Ok(result);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    [HttpGet("/api/quizzes/bank-lessons")]
    public async Task<ActionResult<List<BankLessonOption>>> GetBankLessons(
        [FromQuery] int? quizId)
    {
        try
        {
            return Ok(await _questionService.GetBankLessonsAsync(User, quizId));
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    [HttpGet("/api/quizzes/missed-questions")]
    public async Task<ActionResult<List<MissedQuestion>>> GetMostMissed(
        [FromQuery] int take = 5)
    {
        try
        {
            return Ok(await _questionService.GetMostMissedAsync(User, take));
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    [HttpPost("from-bank")]
    [ValidateAntiForgeryToken]
    public async Task<ActionResult<QuizQuestionsResponse>> AddFromBank(
        int quizId,
        [FromBody] AddBankQuestionsRequest request)
    {
        try
        {
            var result = await _questionService.AddFromBankAsync(
                User,
                quizId,
                request);

            return result is null ? NotFound() : Ok(result);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (ValidationException exception)
        {
            return Problem(
                detail: exception.Message,
                statusCode: StatusCodes.Status400BadRequest);
        }
    }

    [HttpGet("{questionId:int}")]
    public async Task<ActionResult<QuestionDetails>> GetQuestion(
        int quizId,
        int questionId)
    {
        try
        {
            var result = await _questionService.GetQuestionAsync(
                User,
                quizId,
                questionId);

            return result is null ? NotFound() : Ok(result);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<ActionResult<QuestionDetails>> CreateQuestion(
        int quizId,
        [FromBody] SaveQuestionRequest request)
    {
        try
        {
            var result = await _questionService.CreateQuestionAsync(
                User,
                quizId,
                request);

            return result is null
                ? NotFound()
                : StatusCode(StatusCodes.Status201Created, result);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (ValidationException exception)
        {
            return Problem(
                detail: exception.Message,
                statusCode: StatusCodes.Status400BadRequest);
        }
    }

    [HttpPut("{questionId:int}")]
    [ValidateAntiForgeryToken]
    public async Task<ActionResult<QuestionDetails>> UpdateQuestion(
        int quizId,
        int questionId,
        [FromBody] SaveQuestionRequest request)
    {
        try
        {
            var result = await _questionService.UpdateQuestionAsync(
                User,
                quizId,
                questionId,
                request);

            return result is null ? NotFound() : Ok(result);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (ValidationException exception)
        {
            return Problem(
                detail: exception.Message,
                statusCode: StatusCodes.Status400BadRequest);
        }
    }

    [HttpDelete("{questionId:int}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteQuestion(
        int quizId,
        int questionId)
    {
        try
        {
            var deleted = await _questionService.DeleteQuestionAsync(
                User,
                quizId,
                questionId);

            return deleted ? NoContent() : NotFound();
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (ValidationException exception)
        {
            return Problem(
                detail: exception.Message,
                statusCode: StatusCodes.Status400BadRequest);
        }
    }

    [HttpPost("{questionId:int}/move")]
    [ValidateAntiForgeryToken]
    public async Task<ActionResult<QuizQuestionsResponse>> MoveQuestion(
        int quizId,
        int questionId,
        [FromQuery] bool up)
    {
        try
        {
            var result = await _questionService.MoveQuestionAsync(
                User,
                quizId,
                questionId,
                up);

            return result is null ? NotFound() : Ok(result);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (ValidationException exception)
        {
            return Problem(
                detail: exception.Message,
                statusCode: StatusCodes.Status400BadRequest);
        }
    }
}