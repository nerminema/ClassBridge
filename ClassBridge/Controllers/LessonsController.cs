using System.ComponentModel.DataAnnotations;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClassBridge.Controllers;

[ApiController]
[Route("api/lessons")]
[Authorize(Roles = AppRoles.Teacher)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class LessonsController : ControllerBase
{
    private readonly LessonService _lessonService;

    public LessonsController(LessonService lessonService)
    {
        _lessonService = lessonService;
    }

    [HttpGet]
    public Task<IActionResult> GetLessons(
        [FromQuery] string? search,
        [FromQuery] int? groupId,
        [FromQuery] int page = 1)
    {
        return RunAsync(async () =>
        {
            var result = await _lessonService.GetLessonsAsync(
                User,
                search,
                groupId,
                page);

            return Ok(result);
        });
    }

    [HttpGet("{id:int}")]
    public Task<IActionResult> GetLesson(int id)
    {
        return RunAsync(async () =>
        {
            var lesson = await _lessonService.GetLessonAsync(User, id);

            return lesson is null ? NotFound() : Ok(lesson);
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> CreateLesson(
        [FromBody] SaveLessonRequest request)
    {
        return RunAsync(async () =>
        {
            var lesson = await _lessonService.CreateLessonAsync(
                User,
                request);

            return StatusCode(StatusCodes.Status201Created, lesson);
        });
    }

    [HttpPut("{id:int}")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> UpdateLesson(
        int id,
        [FromBody] SaveLessonRequest request)
    {
        return RunAsync(async () =>
        {
            var lesson = await _lessonService.UpdateLessonAsync(
                User,
                id,
                request);

            return lesson is null ? NotFound() : Ok(lesson);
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