using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Controllers;

[ApiController]
[Route("api/announcements")]
[Authorize(Roles = AppRoles.Teacher)]
public sealed class AnnouncementsController : ControllerBase
{
    private readonly AnnouncementService _announcements;

    public AnnouncementsController(AnnouncementService announcements)
    {
        _announcements = announcements;
    }

    [HttpGet]
    public Task<IActionResult> GetAll(
        [FromQuery] string? search,
        [FromQuery] int? groupId,
        [FromQuery] AnnouncementStatusFilter status =
            AnnouncementStatusFilter.All,
        [FromQuery] int page = 1)
    {
        return RunAsync(async () =>
            Ok(await _announcements.GetAnnouncementsAsync(
                User,
                search,
                groupId,
                status,
                page)));
    }

    [HttpGet("{id:int}")]
    public Task<IActionResult> Get(int id)
    {
        return RunAsync(async () =>
        {
            var item = await _announcements.GetAnnouncementAsync(User, id);

            return item is null
                ? NotFound()
                : Ok(item);
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Create(
        [FromBody] SaveAnnouncementRequest request)
    {
        return RunAsync(async () =>
            Ok(await _announcements.CreateAnnouncementAsync(
                User,
                request)));
    }

    [HttpPut("{id:int}")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Update(
        int id,
        [FromBody] SaveAnnouncementRequest request)
    {
        return RunAsync(async () =>
        {
            var item = await _announcements.UpdateAnnouncementAsync(
                User,
                id,
                request);

            return item is null
                ? NotFound()
                : Ok(item);
        });
    }

    [HttpPost("{id:int}/publish")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Publish(int id)
    {
        return SetPublishedAsync(id, true);
    }

    [HttpPost("{id:int}/unpublish")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Unpublish(int id)
    {
        return SetPublishedAsync(id, false);
    }

    [HttpDelete("{id:int}")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Delete(int id)
    {
        return RunAsync(async () =>
        {
            var deleted = await _announcements.ArchiveAnnouncementAsync(
                User,
                id);

            return deleted
                ? NoContent()
                : NotFound();
        });
    }

    private Task<IActionResult> SetPublishedAsync(int id, bool isPublished)
    {
        return RunAsync(async () =>
        {
            var item = await _announcements.SetPublishedAsync(
                User,
                id,
                isPublished);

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