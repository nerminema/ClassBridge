using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Controllers;

[ApiController]
[Route("api/notification-deliveries")]
[Authorize(Roles = AppRoles.Teacher)]
public sealed class NotificationDeliveriesController : ControllerBase
{
    private readonly NotificationDeliveryService _deliveries;

    public NotificationDeliveriesController(
        NotificationDeliveryService deliveries)
    {
        _deliveries = deliveries;
    }

    [HttpGet]
    public Task<IActionResult> GetAll(
        [FromQuery] DeliveryStatus? status,
        [FromQuery] int page = 1)
    {
        return RunAsync(async () =>
            Ok(await _deliveries.GetDeliveriesAsync(User, status, page)));
    }

    [HttpPost("{id:int}/retry")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Retry(int id)
    {
        return RunAsync(async () =>
        {
            var item = await _deliveries.RetryAsync(User, id);

            return item is null
                ? NotFound()
                : Ok(item);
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