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
[Authorize(Roles = AppRoles.Teacher)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class AssignmentsController : ControllerBase
{
    private readonly AssignmentService _assignmentService;

    public AssignmentsController(AssignmentService assignmentService)
    {
        _assignmentService = assignmentService;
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
}