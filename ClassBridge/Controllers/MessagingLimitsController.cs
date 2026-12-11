using System.ComponentModel.DataAnnotations;
using ClassBridge.Client.Contracts;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClassBridge.Controllers;

[ApiController]
[Route("api/messaging-limits")]
[Authorize]
public class MessagingLimitsController : ControllerBase
{
    private readonly MessagingLimitService _limits;

    public MessagingLimitsController(MessagingLimitService limits)
    {
        _limits = limits;
    }

    [HttpGet]
    public Task<IActionResult> Get(CancellationToken cancellationToken) =>
        RunAsync(async () => Ok(await _limits.GetSettingsAsync(User, cancellationToken)));

    [HttpPut("default")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> SetDefault(
        [FromBody] UpdateDefaultLimitRequest request,
        CancellationToken cancellationToken) =>
        RunAsync(async () =>
        {
            await _limits.SetDefaultAsync(User, request.DailyLimit, cancellationToken);
            return NoContent();
        });

    [HttpPut("users/{userId}")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> SetUser(
        string userId,
        [FromBody] SetUserLimitRequest request,
        CancellationToken cancellationToken) =>
        RunAsync(async () =>
        {
            await _limits.SetUserLimitAsync(User, userId, request.DailyLimit, cancellationToken);
            return NoContent();
        });

    [HttpDelete("users/{userId}")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> RemoveUser(
        string userId,
        CancellationToken cancellationToken) =>
        RunAsync(async () =>
        {
            await _limits.RemoveUserLimitAsync(User, userId, cancellationToken);
            return NoContent();
        });

    private async Task<IActionResult> RunAsync(Func<Task<IActionResult>> action)
    {
        try
        {
            return await action();
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (ValidationException exception)
        {
            return Problem(
                detail: exception.Message,
                statusCode: StatusCodes.Status400BadRequest);
        }
    }
}