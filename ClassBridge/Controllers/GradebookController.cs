using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClassBridge.Controllers;

[ApiController]
[Route("api/gradebook")]
[Authorize(Roles = AppRoles.Teacher)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class GradebookController : ControllerBase
{
    private readonly GradebookService _service;

    public GradebookController(GradebookService service) => _service = service;

    [HttpGet]
    public async Task<ActionResult<List<GradebookRow>>> Get(
        [FromQuery] int? groupId = null)
    {
        try
        {
            return Ok(await _service.GetAsync(User, groupId));
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }
}