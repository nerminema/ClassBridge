using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;

namespace ClassBridge.Controllers;

[ApiController]
[Authorize(Roles = AppRoles.Staff)]
public sealed class MaterialsController : ControllerBase
{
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

    // No size limit: lesson videos can be several GB. The multipart body
    // is streamed straight to disk (never buffered in memory or a temp
    // file). The antiforgery token comes in the X-CSRF-TOKEN header, so
    // validating it does not read the body. Send "title" before "file".
    [HttpPost("api/lessons/{lessonId:int}/materials")]
    [ValidateAntiForgeryToken]
    [DisableRequestSizeLimit]
    [DisableFormValueModelBinding]
    public Task<IActionResult> Upload(
        int lessonId,
        CancellationToken cancellationToken)
    {
        return RunAsync(async () =>
        {
            if (!MediaTypeHeaderValue.TryParse(Request.ContentType, out var mediaType) ||
                !mediaType.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase) ||
                HeaderUtilities.RemoveQuotes(mediaType.Boundary).Value is not { Length: > 0 and <= 200 } boundary)
            {
                throw new ValidationException("Choose a file to upload.");
            }

            var reader = new MultipartReader(boundary, Request.Body);
            string? title = null;

            while (await reader.ReadNextSectionAsync(cancellationToken) is { } section)
            {
                if (!ContentDispositionHeaderValue.TryParse(
                        section.ContentDisposition,
                        out var disposition))
                {
                    continue;
                }

                if (disposition.IsFileDisposition())
                {
                    var fileName = disposition.FileNameStar.Value
                        ?? disposition.FileName.Value
                        ?? string.Empty;

                    var item = await _materials.UploadAsync(
                        User,
                        lessonId,
                        title,
                        HeaderUtilities.RemoveQuotes(fileName).Value ?? fileName,
                        section.Body,
                        cancellationToken);

                    return item is null
                        ? NotFound()
                        : Ok(item);
                }

                if (disposition.Name.Value == "title")
                {
                    // A title is at most 200 characters; read a little more
                    // so a longer one is still trimmed, never the whole body.
                    using var text = new StreamReader(section.Body);
                    var buffer = new char[1000];
                    var read = await text.ReadBlockAsync(buffer, cancellationToken);
                    title = new string(buffer, 0, read);
                }
            }

            throw new ValidationException("Choose a file to upload.");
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
    [FromQuery] bool inline = false,
    [FromQuery] string? quality = null)
    {
        try
        {
            var file = await _materials.OpenMaterialAsync(User, id, quality);

            if (file is null)
            {
                return NotFound();
            }

            // Never let the browser guess a different type.
            Response.Headers["X-Content-Type-Options"] = "nosniff";

            // Only safe, viewable types may be shown in the browser.
            // Everything else is always a download.
            // Range requests let the video player seek without downloading
            // the whole file first.
            if (inline && IsViewable(file.ContentType))
            {
                // No file name here: the browser shows it inline.
                return File(file.Content, file.ContentType, enableRangeProcessing: true);
            }

            return File(file.Content, file.ContentType, file.FileName, enableRangeProcessing: true);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    internal static bool IsViewable(string contentType)
    {
        return contentType == "application/pdf" ||
               contentType == "text/plain" ||
               contentType is "video/mp4" or "video/webm" or "video/quicktime" ||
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