using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClassBridge.Controllers;

[ApiController]
[Route("api/family")]
[Authorize(Roles = AppRoles.Parent)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class FamilyController(StudentProgressService progress) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<List<FamilyChild>>> Get()
    {
        try { return Ok(await progress.GetFamilyAsync(User)); }
        catch (UnauthorizedAccessException) { return Forbid(); }
    }
}
