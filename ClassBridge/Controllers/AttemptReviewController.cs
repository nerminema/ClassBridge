using System.ComponentModel.DataAnnotations;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClassBridge.Controllers;

[ApiController]
[Route("api/attempts/{attemptId:int}/review")]
[Authorize(Roles = AppRoles.Teacher)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class AttemptReviewController : ControllerBase
{
    private readonly AttemptReviewService _service;

    public AttemptReviewController(AttemptReviewService service) => _service = service;

    [HttpGet]
    public Task<ActionResult<AttemptReviewDetails>> Get(int attemptId) =>
        RunAsync(() => _service.GetAsync(User, attemptId));

    [HttpPut]
    [ValidateAntiForgeryToken]
    public Task<ActionResult<AttemptReviewDetails>> Save(int attemptId, [FromBody] SaveMarksRequest request) =>
        RunAsync(() => _service.SaveAsync(User, attemptId, request));

    private async Task<ActionResult<AttemptReviewDetails>> RunAsync(
        Func<Task<AttemptReviewDetails?>> action)
    {
        try
        {
            var result = await action();

            return result is null ? NotFound() : Ok(result);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (ValidationException exception)
        {
            return Problem(detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }
}