using System.ComponentModel.DataAnnotations;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClassBridge.Controllers;

// The student's side of a group: lessons and materials, homework and
// quizzes. Students only; the service checks the group on every call.
[ApiController]
[Route("api/student")]
[Authorize(Roles = AppRoles.Student)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class StudentWorkController : ControllerBase
{
    // All the files plus a little room for the form fields.
    private const long SubmitLimitBytes =
        HomeworkFileLimits.MaxFiles * HomeworkFileLimits.MaxFileBytes +
        1024 * 1024;

    private readonly StudentWorkService _work;
    private readonly MaterialService _materials;
    private readonly StudentProgressService _progress;

    public StudentWorkController(
        StudentWorkService work,
        MaterialService materials,
        StudentProgressService progress)
    {
        _work = work;
        _materials = materials;
        _progress = progress;
    }

    // Homework, quizzes and grades across all the student's groups.
    [HttpGet("progress")]
    public Task<IActionResult> GetProgress()
    {
        return RunAsync(async () => Ok(await _progress.GetAsync(User)));
    }

    [HttpGet("lessons/{id:int}")]
    public Task<IActionResult> GetLesson(int id)
    {
        return RunAsync(async () =>
        {
            var lesson = await _work.GetLessonAsync(User, id);

            return lesson is null ? NotFound() : Ok(lesson);
        });
    }

    [HttpGet("materials/{id:int}/download")]
    public async Task<IActionResult> Download(
        int id,
        [FromQuery] bool inline = false)
    {
        try
        {
            var file = await _materials.OpenForStudentAsync(User, id);

            if (file is null)
            {
                return NotFound();
            }

            // Never let the browser guess a different type.
            Response.Headers["X-Content-Type-Options"] = "nosniff";

            // Lesson videos only stream into the page's player: no
            // download, and no opening the address in a tab of its own.
            // (Sec-Fetch-Dest is "video" for the player, "document" for a tab.)
            if (file.ContentType.StartsWith("video/", StringComparison.OrdinalIgnoreCase))
            {
                var dest = Request.Headers["Sec-Fetch-Dest"].ToString();

                if (dest is "document" or "iframe" or "embed" or "object")
                {
                    await file.Content.DisposeAsync();
                    return NotFound();
                }

                Response.Headers.CacheControl = "no-store";
                return File(file.Content, file.ContentType, enableRangeProcessing: true);
            }

            // Only safe, viewable types may be shown in the browser.
            // Range requests let lesson videos stream and seek.
            if (inline && MaterialsController.IsViewable(file.ContentType))
            {
                return File(file.Content, file.ContentType, enableRangeProcessing: true);
            }

            return File(file.Content, file.ContentType, file.FileName, enableRangeProcessing: true);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    [HttpGet("homework/{id:int}")]
    public Task<IActionResult> GetHomework(int id)
    {
        return RunAsync(async () =>
        {
            var homework = await _work.GetHomeworkAsync(User, id);

            return homework is null ? NotFound() : Ok(homework);
        });
    }

    // The student's own file: always a download, never shown in the page.
    [HttpGet("homework-files/{id:int}")]
    public async Task<IActionResult> DownloadHomeworkFile(int id)
    {
        try
        {
            var file = await _work.OpenHomeworkFileAsync(User, id);

            if (file is null)
            {
                return NotFound();
            }

            Response.Headers["X-Content-Type-Options"] = "nosniff";

            return File(file.Content, file.ContentType, file.FileName);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    // Multipart: the answer text, the ids of earlier files to keep, and
    // the new files.
    [HttpPost("homework/{id:int}/submission")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(SubmitLimitBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = SubmitLimitBytes)]
    public Task<IActionResult> SubmitHomework(
        int id,
        [FromForm] string? responseText,
        [FromForm] List<int>? keepFileIds,
        [FromForm] List<IFormFile>? files,
        CancellationToken cancellationToken)
    {
        return RunAsync(async () =>
        {
            var uploads = new List<HomeworkUpload>();

            try
            {
                foreach (var file in files ?? [])
                {
                    if (file.Length > HomeworkFileLimits.MaxFileBytes)
                    {
                        throw new ValidationException(
                            "Each file must be 10 MB or smaller.");
                    }

                    uploads.Add(new HomeworkUpload
                    {
                        FileName = file.FileName,
                        Content = file.OpenReadStream()
                    });
                }

                var homework = await _work.SubmitHomeworkAsync(
                    User,
                    id,
                    new SubmitHomeworkRequest
                    {
                        ResponseText = responseText ?? string.Empty,
                        KeepFileIds = keepFileIds ?? []
                    },
                    uploads,
                    cancellationToken);

                return homework is null ? NotFound() : Ok(homework);
            }
            finally
            {
                foreach (var upload in uploads)
                {
                    await upload.Content.DisposeAsync();
                }
            }
        });
    }

    [HttpGet("quizzes/{id:int}")]
    public Task<IActionResult> GetQuiz(int id)
    {
        return RunAsync(async () =>
        {
            var quiz = await _work.GetQuizAsync(User, id);

            return quiz is null ? NotFound() : Ok(quiz);
        });
    }

    [HttpPost("quizzes/{id:int}/attempts")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> StartAttempt(int id)
    {
        return RunAsync(async () =>
        {
            var attempt = await _work.StartAttemptAsync(User, id);

            return attempt is null ? NotFound() : Ok(attempt);
        });
    }

    [HttpGet("attempts/{id:int}")]
    public Task<IActionResult> GetAttempt(int id)
    {
        return RunAsync(async () =>
        {
            var attempt = await _work.GetAttemptAsync(User, id);

            return attempt is null ? NotFound() : Ok(attempt);
        });
    }

    [HttpPut("attempts/{id:int}/answers")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> SaveAnswers(
        int id,
        [FromBody] SaveAttemptAnswersRequest request)
    {
        return RunAsync(async () =>
            await _work.SaveAnswersAsync(User, id, request)
                ? NoContent()
                : NotFound());
    }

    [HttpPost("attempts/{id:int}/submit")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> SubmitAttempt(
        int id,
        [FromBody] SaveAttemptAnswersRequest? request)
    {
        return RunAsync(async () =>
        {
            var summary = await _work.SubmitAttemptAsync(User, id, request);

            return summary is null ? NotFound() : Ok(summary);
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
