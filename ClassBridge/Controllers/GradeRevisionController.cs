using System.ComponentModel.DataAnnotations;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClassBridge.Controllers;

[ApiController]
[Route("api/grade-revisions/{type}/{recordId:int}")]
[Authorize(Roles = AppRoles.Teacher)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class GradeRevisionController : ControllerBase
{
    private readonly GradeRevisionService _service;

    public GradeRevisionController(GradeRevisionService service) => _service = service;

    [HttpGet]
    public async Task<ActionResult<List<GradeRevisionItem>>> Get(string type, int recordId)
    {
        try
        {
            return Ok(await _service.GetAsync(User, type, recordId));
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (ValidationException exception)
        {
            return Problem(detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Revise(
        string type, int recordId, [FromBody] ReviseGradeRequest request)
    {
        try
        {
            await _service.ReviseAsync(User, type, recordId, request);

            return NoContent();
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (ValidationException exception)
        {
            return Problem(detail: exception.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }
}