using System.ComponentModel.DataAnnotations;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClassBridge.Controllers;

[ApiController]
[Route("api/quizzes")]
[Authorize(Roles = AppRoles.Teacher)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class QuizzesController : ControllerBase
{
    private readonly QuizService _quizService;

    public QuizzesController(QuizService quizService)
    {
        _quizService = quizService;
    }

    [HttpGet]
    public async Task<ActionResult<QuizListResponse>> GetQuizzes(
        [FromQuery] string? search,
        [FromQuery] QuizStatus? status,
        [FromQuery] int page = 1,
        [FromQuery] int? groupId = null)
    {
        try
        {
            var result = await _quizService.GetQuizzesAsync(
                User,
                search,
                status,
                page,
                groupId);

            return Ok(result);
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

    [HttpGet("antiforgery-token")]
    public IActionResult GetAntiforgeryToken(
        [FromServices] IAntiforgery antiforgery)
    {
        var tokens = antiforgery.GetAndStoreTokens(HttpContext);

        return Ok(new
        {
            token = tokens.RequestToken
        });
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<QuizDetails>> GetQuiz(int id)
    {
        try
        {
            var quiz = await _quizService.GetQuizAsync(User, id);

            return quiz is null ? NotFound() : Ok(quiz);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<ActionResult<QuizDetails>> CreateQuiz(
        [FromBody] SaveQuizRequest request)
    {
        try
        {
            var quiz = await _quizService.CreateQuizAsync(User, request);

            return StatusCode(StatusCodes.Status201Created, quiz);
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

    [HttpPut("{id:int}")]
    [ValidateAntiForgeryToken]
    public async Task<ActionResult<QuizDetails>> UpdateQuiz(
        int id,
        [FromBody] SaveQuizRequest request)
    {
        try
        {
            var quiz = await _quizService.UpdateQuizAsync(
                User,
                id,
                request);

            return quiz is null ? NotFound() : Ok(quiz);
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