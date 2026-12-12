using System.ComponentModel.DataAnnotations;
using ClassBridge.Client.Contracts;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClassBridge.Controllers;

// Open to every signed-in user: each one manages only their own settings.
[ApiController]
[Route("api/notification-preferences")]
[Authorize]
public sealed class NotificationPreferencesController : ControllerBase
{
    private readonly NotificationPreferenceService _preferences;

    public NotificationPreferencesController(
        NotificationPreferenceService preferences)
    {
        _preferences = preferences;
    }

    [HttpGet]
    public Task<IActionResult> Get()
    {
        return RunAsync(async () =>
            Ok(await _preferences.GetPreferencesAsync(User)));
    }

    [HttpPut]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Save(
        [FromBody] SaveNotificationPreferencesRequest request)
    {
        return RunAsync(async () =>
            Ok(await _preferences.SavePreferencesAsync(User, request)));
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