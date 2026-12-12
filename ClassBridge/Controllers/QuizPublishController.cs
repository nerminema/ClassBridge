using System.ComponentModel.DataAnnotations;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClassBridge.Controllers;

[ApiController]
[Route("api/quizzes")]
[Authorize(Roles = AppRoles.Teacher)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class QuizPublishController : ControllerBase
{
    private readonly QuizPublishService _quizService;

    public QuizPublishController(QuizPublishService quizService)
    {
        _quizService = quizService;
    }

    [HttpGet("{id:int}/preview")]
    public async Task<ActionResult<QuizPreview>> GetPreview(int id)
    {
        try
        {
            var result = await _quizService.GetPreviewAsync(User, id);

            return result is null ? NotFound() : Ok(result);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    [HttpPost("{id:int}/publish")]
    [ValidateAntiForgeryToken]
    public Task<ActionResult<QuizPreview>> Publish(int id) =>
        SetPublishedAsync(id, true);

    [HttpPost("{id:int}/unpublish")]
    [ValidateAntiForgeryToken]
    public Task<ActionResult<QuizPreview>> Unpublish(int id) =>
        SetPublishedAsync(id, false);

    private async Task<ActionResult<QuizPreview>> SetPublishedAsync(
        int id,
        bool publish)
    {
        try
        {
            var result = await _quizService.SetPublishedAsync(User, id, publish);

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