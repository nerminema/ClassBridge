using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClassBridge.Controllers;

// Watching an open camera quiz attempt: the teacher, or an assistant of the
// quiz's group. The student's browser sends the pieces through
// StudentWorkController.
[ApiController]
[Route("api/attempts/{attemptId:int}/recording")]
[Authorize(Roles = AppRoles.Staff)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class QuizRecordingController : ControllerBase
{
    private readonly QuizRecordingService _recordings;

    public QuizRecordingController(QuizRecordingService recordings) => _recordings = recordings;

    [HttpGet]
    public async Task<IActionResult> Get(int attemptId)
    {
        try
        {
            var recording = await _recordings.GetAsync(User, attemptId);

            return recording is null ? NotFound() : Ok(recording);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    // One part of the video, in ranges so the player can seek.
    [HttpGet("{recordingId:int}")]
    public async Task<IActionResult> Play(int attemptId, int recordingId)
    {
        try
        {
            var part = await _recordings.OpenAsync(User, attemptId, recordingId);

            if (part is null)
            {
                return NotFound();
            }

            Response.Headers["X-Content-Type-Options"] = "nosniff";

            return File(part.Value.Content, part.Value.ContentType, enableRangeProcessing: true);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }
}
