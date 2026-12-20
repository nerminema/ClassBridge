using System.ComponentModel.DataAnnotations;
using ClassBridge.Client.Contracts;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClassBridge.Controllers;

// Open to every signed-in user: each one only sees their own
// notifications (the service filters by the current user).
[ApiController]
[Route("api/notifications")]
[Authorize]
public sealed class NotificationsController : ControllerBase
{
    private readonly NotificationService _notifications;

    public NotificationsController(NotificationService notifications)
    {
        _notifications = notifications;
    }

    [HttpGet]
    public Task<IActionResult> GetAll(
        [FromQuery] NotificationFilter filter = NotificationFilter.All,
        [FromQuery] int page = 1)
    {
        return RunAsync(async () =>
            Ok(await _notifications.GetNotificationsAsync(
                User,
                filter,
                page)));
    }

    [HttpGet("unread-count")]
    public Task<IActionResult> GetUnreadCount()
    {
        return RunAsync(async () =>
            Ok(await _notifications.GetUnreadCountAsync(User)));
    }

    [HttpPost("{id:int}/read")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> MarkAsRead(int id)
    {
        return RunAsync(async () =>
            await _notifications.MarkAsReadAsync(User, id)
                ? NoContent()
                : NotFound());
    }

    [HttpDelete("{id:int}")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Delete(int id)
    {
        return RunAsync(async () =>
            await _notifications.DeleteAsync(User, id)
                ? NoContent()
                : NotFound());
    }

    [HttpPost("read-all")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> MarkAllAsRead()
    {
        return RunAsync(async () =>
            Ok(await _notifications.MarkAllAsReadAsync(User)));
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