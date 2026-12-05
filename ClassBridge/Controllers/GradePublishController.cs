using System.ComponentModel.DataAnnotations;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClassBridge.Controllers;

[ApiController]
[Route("api/grade-publication")]
[Authorize(Roles = AppRoles.Teacher)]
public class GradePublishController : ControllerBase
{
    private readonly GradePublishService _service;

    public GradePublishController(GradePublishService service) => _service = service;

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Publish([FromBody] PublishGradesRequest request)
    {
        try
        {
            await _service.PublishAsync(User, request);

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