using System.ComponentModel.DataAnnotations;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClassBridge.Controllers;

[ApiController]
[Route("api/sessions")]
// Assistants may only list their groups' sessions (to link a lesson to
// one); every other action is the teacher's.
[Authorize(Roles = AppRoles.Staff)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class SessionsController : ControllerBase
{
    private readonly SessionService _sessionService;

    public SessionsController(SessionService sessionService)
    {
        _sessionService = sessionService;
    }

    [HttpGet]
    public Task<IActionResult> GetSessions(
        [FromQuery] DateTime from,
        [FromQuery] DateTime to,
        [FromQuery] int? groupId)
    {
        return RunAsync(async () =>
        {
            var sessions = await _sessionService.GetSessionsAsync(
                User,
                from,
                to,
                groupId);

            return Ok(sessions);
        });
    }

    [HttpGet("{id:int}")]
    [Authorize(Roles = AppRoles.Teacher)]
    public Task<IActionResult> GetSession(int id)
    {
        return RunAsync(async () =>
        {
            var session = await _sessionService.GetSessionAsync(User, id);

            return session is null ? NotFound() : Ok(session);
        });
    }

    [HttpPost]
    [Authorize(Roles = AppRoles.Teacher)]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> CreateSession(
        [FromBody] SaveSessionRequest request)
    {
        return RunAsync(async () =>
        {
            var session = await _sessionService.CreateSessionAsync(
                User,
                request);

            return StatusCode(StatusCodes.Status201Created, session);
        });
    }

    [HttpPut("{id:int}")]
    [Authorize(Roles = AppRoles.Teacher)]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> UpdateSession(
        int id,
        [FromBody] SaveSessionRequest request)
    {
        return RunAsync(async () =>
        {
            var session = await _sessionService.UpdateSessionAsync(
                User,
                id,
                request);

            return session is null ? NotFound() : Ok(session);
        });
    }

    [HttpPost("{id:int}/cancel")]
    [Authorize(Roles = AppRoles.Teacher)]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> CancelSession(
        int id,
        [FromBody] CancelSessionRequest request)
    {
        return RunAsync(async () =>
        {
            var session = await _sessionService.CancelSessionAsync(
                User,
                id,
                request);

            return session is null ? NotFound() : Ok(session);
        });
    }

    private async Task<IActionResult> RunAsync(
        Func<Task<IActionResult>> action)
    {
        try
        {
            return await action();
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