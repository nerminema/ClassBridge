using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClassBridge.Controllers;

[ApiController]
[Route("api/quizzes/{quizId:int}/attempts")]
[Authorize(Roles = AppRoles.Staff)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class QuizAttemptsController : ControllerBase
{
    private readonly QuizAttemptService _attemptService;
    private readonly QuizRemarkService _remarkService;

    public QuizAttemptsController(
        QuizAttemptService attemptService,
        QuizRemarkService remarkService)
    {
        _attemptService = attemptService;
        _remarkService = remarkService;
    }

    // apply=false only reports what would change.
    [HttpPost("remark")]
    public async Task<ActionResult<QuizRemarkResult>> Remark(
        int quizId,
        [FromQuery] bool apply = false)
    {
        try
        {
            var result = await _remarkService.RemarkAsync(User, quizId, apply);

            return result is null ? NotFound() : Ok(result);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    [HttpGet]
    public async Task<ActionResult<QuizAttemptsResponse>> GetAttempts(
        int quizId)
    {
        try
        {
            var result = await _attemptService.GetAttemptsAsync(
                User,
                quizId);

            return result is null ? NotFound() : Ok(result);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }
}