using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;

namespace ClassBridge.Controllers;

[ApiController]
[Authorize(Roles = AppRoles.Teacher)]
public sealed class MaterialsController : ControllerBase
{
    // Request size is a little above the file limit to leave room for
    // the multipart headers and the title field.
    private const long RequestLimitBytes =
        MaterialLimits.MaxSizeBytes + 1024 * 1024;

    private readonly MaterialService _materials;

    public MaterialsController(MaterialService materials)
    {
        _materials = materials;
    }

    [HttpGet("api/lessons/{lessonId:int}/materials")]
    public Task<IActionResult> GetByLesson(int lessonId)
    {
        return RunAsync(async () =>
        {
            var items = await _materials.GetMaterialsAsync(User, lessonId);

            return items is null
                ? NotFound()
                : Ok(items);
        });
    }

    [HttpPost("api/lessons/{lessonId:int}/materials")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(RequestLimitBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = RequestLimitBytes)]
    public Task<IActionResult> Upload(
        int lessonId,
        [FromForm] IFormFile? file,
        [FromForm] string? title,
        CancellationToken cancellationToken)
    {
        return RunAsync(async () =>
        {
            if (file is null || file.Length == 0)
            {
                throw new ValidationException("Choose a file to upload.");
            }

            if (file.Length > MaterialLimits.MaxSizeBytes)
            {
                throw new ValidationException(
                    "The file is larger than 20 MB.");
            }

            await using var stream = file.OpenReadStream();

            var item = await _materials.UploadAsync(
                User,
                lessonId,
                title,
                file.FileName,
                stream,
                cancellationToken);

            return item is null
                ? NotFound()
                : Ok(item);
        });
    }

    [HttpPut("api/materials/{id:int}")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Update(
        int id,
        [FromBody] UpdateMaterialRequest request)
    {
        return RunAsync(async () =>
        {
            var item = await _materials.UpdateMaterialAsync(
                User,
                id,
                request);

            return item is null
                ? NotFound()
                : Ok(item);
        });
    }

    [HttpDelete("api/materials/{id:int}")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Delete(int id)
    {
        return RunAsync(async () =>
        {
            var deleted = await _materials.DeleteMaterialAsync(User, id);

            return deleted
                ? NoContent()
                : NotFound();
        });
    }

    [HttpGet("api/materials/{id:int}/download")]
    public async Task<IActionResult> Download(
    int id,
    [FromQuery] bool inline = false)
    {
        try
        {
            var file = await _materials.OpenMaterialAsync(User, id);

            if (file is null)
            {
                return NotFound();
            }

            // Never let the browser guess a different type.
            Response.Headers["X-Content-Type-Options"] = "nosniff";

            // Only safe, viewable types may be shown in the browser.
            // Everything else is always a download.
            if (inline && IsViewable(file.ContentType))
            {
                // No file name here: the browser shows it inline.
                return File(file.Content, file.ContentType);
            }

            return File(file.Content, file.ContentType, file.FileName);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    private static bool IsViewable(string contentType)
    {
        return contentType == "application/pdf" ||
               contentType == "text/plain" ||
               contentType.StartsWith(
                   "image/",
                   StringComparison.OrdinalIgnoreCase);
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