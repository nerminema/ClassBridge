using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClassBridge.Controllers;

// Antiforgery token for any signed-in user. The existing endpoint in
// StudentsController is limited to teachers, so students and parents
// could not send POST or PUT requests from the browser.
[ApiController]
[Route("api/antiforgery-token")]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AntiforgeryController : ControllerBase
{
    [HttpGet]
    public IActionResult Get([FromServices] IAntiforgery antiforgery) =>
        Ok(new { token = antiforgery.GetAndStoreTokens(HttpContext).RequestToken });
}