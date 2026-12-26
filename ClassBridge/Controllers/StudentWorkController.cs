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
    private readonly AssignmentMaterialService _assignmentMaterials;
    private readonly StudentProgressService _progress;
    private readonly QuizRecordingService _recordings;

    public StudentWorkController(
        StudentWorkService work,
        MaterialService materials,
        AssignmentMaterialService assignmentMaterials,
        StudentProgressService progress,
        QuizRecordingService recordings)
    {
        _work = work;
        _materials = materials;
        _assignmentMaterials = assignmentMaterials;
        _progress = progress;
        _recordings = recordings;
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

    // A student only ever sees this inside the page's own viewer: never as
    // a download, and never as a browser tab or frame of its own (so the
    // bytes cannot be saved, reopened unprotected, or linked around).
    [HttpGet("materials/{id:int}/download")]
    public async Task<IActionResult> Download(
        int id,
        [FromQuery] string? quality = null)
    {
        try
        {
            var file = await _materials.OpenForStudentAsync(User, id, quality);

            if (file is null)
            {
                return NotFound();
            }

            var isVideo = file.ContentType.StartsWith("video/", StringComparison.OrdinalIgnoreCase);

            // No safe in-page viewer exists for this type (Office documents
            // and the like); it is never handed to a student.
            if (!isVideo && !MaterialsController.IsViewable(file.ContentType))
            {
                await file.Content.DisposeAsync();
                return NotFound();
            }

            // Never let the browser guess a different type.
            Response.Headers["X-Content-Type-Options"] = "nosniff";
            Response.Headers.CacheControl = "no-store";

            // Sec-Fetch-Dest is "video"/"image" for the player's own tags,
            // "iframe" for the page's own PDF/text viewer, "document" for a
            // tab typed or pasted in directly. A video never needs an
            // iframe of its own, so that is blocked for it too.
            var dest = Request.Headers["Sec-Fetch-Dest"].ToString();
            var blocked = isVideo
                ? dest is "document" or "iframe" or "embed" or "object"
                : dest is "document" or "embed" or "object";

            if (blocked)
            {
                await file.Content.DisposeAsync();
                return NotFound();
            }

            // No file name: never offered as a "Save as", only shown inline.
            return File(file.Content, file.ContentType, enableRangeProcessing: true);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    // A teacher-attached reference file (worksheet, reading): meant to be
    // downloaded and filled in, unlike lesson materials, so this is an
    // ordinary attachment download, not the view-only viewer above.
    [HttpGet("assignment-materials/{id:int}/download")]
    public async Task<IActionResult> DownloadAssignmentMaterial(int id)
    {
        try
        {
            var file = await _assignmentMaterials.OpenForStudentAsync(User, id);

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

    [HttpPost("attempts/{id:int}/away")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> ReportAway(
        int id,
        [FromBody] QuizAwayReport report)
    {
        return RunAsync(async () =>
        {
            var state = await _work.ReportAwayAsync(User, id, report);

            return state is null ? NotFound() : Ok(state);
        });
    }

    // One piece of the camera recording of an open camera quiz, as raw
    // bytes (cb-camera.js).
    [HttpPost("attempts/{id:int}/recording")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(QuizRecordingService.MaxPieceBytes)]
    public Task<IActionResult> AppendRecording(
        int id,
        [FromQuery] long key,
        [FromQuery] long offset,
        [FromQuery] int elapsedMs,
        [FromQuery] string? type,
        CancellationToken cancellationToken)
    {
        return RunAsync(async () =>
        {
            using var piece = new MemoryStream();
            await Request.Body.CopyToAsync(piece, cancellationToken);

            var result = await _recordings.AppendAsync(
                User, id, key, offset, elapsedMs, type,
                piece.GetBuffer().AsMemory(0, (int)piece.Length), cancellationToken);

            // Problem() writes a body, so the not-found page is not run
            // again for these.
            return result switch
            {
                RecordingResult.Saved => NoContent(),
                RecordingResult.NotFound => NotFound(),
                RecordingResult.Gap => Problem(statusCode: StatusCodes.Status409Conflict),
                RecordingResult.Busy => Problem(statusCode: StatusCodes.Status503ServiceUnavailable),
                _ => Problem(statusCode: StatusCodes.Status422UnprocessableEntity)
            };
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
