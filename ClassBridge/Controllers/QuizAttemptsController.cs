using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClassBridge.Controllers;

[ApiController]
[Route("api/quizzes/{quizId:int}/attempts")]
[Authorize(Roles = AppRoles.Teacher)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class QuizAttemptsController : ControllerBase
{
    private readonly QuizAttemptService _attemptService;

    public QuizAttemptsController(QuizAttemptService attemptService)
    {
        _attemptService = attemptService;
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