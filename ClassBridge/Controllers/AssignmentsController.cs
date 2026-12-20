using System.ComponentModel.DataAnnotations;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClassBridge.Controllers;

[ApiController]
[Route("api/assignments")]
[Authorize(Roles = AppRoles.Staff)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class AssignmentsController : ControllerBase
{
    private const long UploadLimitBytes =
        AssignmentMaterialLimits.MaxFileBytes + 1024 * 1024;

    private readonly AssignmentService _assignmentService;
    private readonly AssignmentMaterialService _materialService;

    public AssignmentsController(
        AssignmentService assignmentService,
        AssignmentMaterialService materialService)
    {
        _assignmentService = assignmentService;
        _materialService = materialService;
    }

    [HttpGet("{assignmentId:int}/materials")]
    public Task<IActionResult> GetMaterials(int assignmentId)
    {
        return RunAsync(async () =>
        {
            var items = await _materialService.GetMaterialsAsync(
                User,
                assignmentId);

            return items is null ? NotFound() : Ok(items);
        });
    }

    [HttpPost("{assignmentId:int}/materials")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(UploadLimitBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = UploadLimitBytes)]
    public Task<IActionResult> UploadMaterial(
        int assignmentId,
        [FromForm] string? title,
        [FromForm] IFormFile file,
        CancellationToken cancellationToken)
    {
        return RunAsync(async () =>
        {
            await using var content = file.OpenReadStream();

            var item = await _materialService.UploadAsync(
                User,
                assignmentId,
                title,
                file.FileName,
                content,
                cancellationToken);

            return item is null ? NotFound() : Ok(item);
        });
    }

    [HttpDelete("~/api/assignment-materials/{id:int}")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> DeleteMaterial(int id)
    {
        return RunAsync(async () =>
        {
            var deleted = await _materialService.DeleteMaterialAsync(User, id);

            return deleted ? NoContent() : NotFound();
        });
    }

    [HttpGet]
    public async Task<ActionResult<AssignmentListResponse>> GetAssignments(
        [FromQuery] string? search,
        [FromQuery] int page = 1,
        [FromQuery] int? groupId = null)
    {
        try
        {
            var result = await _assignmentService.GetAssignmentsAsync(
                User,
                search,
                page,
                groupId);

            return Ok(result);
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

    [HttpGet("antiforgery-token")]
    public IActionResult GetAntiforgeryToken(
        [FromServices] IAntiforgery antiforgery)
    {
        var tokens = antiforgery.GetAndStoreTokens(HttpContext);

        return Ok(new
        {
            token = tokens.RequestToken
        });
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<AssignmentDetails>> GetAssignment(int id)
    {
        try
        {
            var assignment = await _assignmentService.GetAssignmentAsync(
                User,
                id);

            return assignment is null ? NotFound() : Ok(assignment);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<ActionResult<AssignmentDetails>> CreateAssignment(
        [FromBody] SaveAssignmentRequest request)
    {
        try
        {
            var assignment = await _assignmentService.CreateAssignmentAsync(
                User,
                request);

            return StatusCode(StatusCodes.Status201Created, assignment);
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

    [HttpPut("{id:int}")]
    [ValidateAntiForgeryToken]
    public async Task<ActionResult<AssignmentDetails>> UpdateAssignment(
        int id,
        [FromBody] SaveAssignmentRequest request)
    {
        try
        {
            var assignment = await _assignmentService.UpdateAssignmentAsync(
                User,
                id,
                request);

            return assignment is null ? NotFound() : Ok(assignment);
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