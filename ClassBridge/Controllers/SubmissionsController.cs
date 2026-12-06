using System.ComponentModel.DataAnnotations;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClassBridge.Controllers;

[ApiController]
[Route("api/assignments/{assignmentId:int}/submissions")]
[Authorize(Roles = AppRoles.Teacher)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class SubmissionsController : ControllerBase
{
    private readonly SubmissionService _submissionService;

    public SubmissionsController(SubmissionService submissionService)
    {
        _submissionService = submissionService;
    }

    [HttpGet]
    public async Task<ActionResult<AssignmentSubmissionsResponse>>
        GetSubmissions(int assignmentId)
    {
        try
        {
            var result = await _submissionService.GetSubmissionsAsync(
                User,
                assignmentId);

            return result is null ? NotFound() : Ok(result);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    // Always a download, never shown inside the page: a student's file is
    // not something to open in the teacher's session.
    [HttpGet("files/{fileId:int}")]
    public async Task<IActionResult> DownloadFile(int assignmentId, int fileId)
    {
        try
        {
            var file = await _submissionService.OpenFileAsync(
                User,
                assignmentId,
                fileId);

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

    [HttpGet("{studentId:int}")]
    public async Task<ActionResult<SubmissionDetails>> GetSubmission(
        int assignmentId,
        int studentId)
    {
        try
        {
            var result = await _submissionService.GetSubmissionAsync(
                User,
                assignmentId,
                studentId);

            return result is null ? NotFound() : Ok(result);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    [HttpPut("{studentId:int}/grade")]
    [ValidateAntiForgeryToken]
    public async Task<ActionResult<SubmissionDetails>> GradeSubmission(
        int assignmentId,
        int studentId,
        [FromBody] GradeSubmissionRequest request)
    {
        try
        {
            var result = await _submissionService.GradeSubmissionAsync(
                User,
                assignmentId,
                studentId,
                request);

            return result is null ? NotFound() : Ok(result);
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