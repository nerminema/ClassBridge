using ClassBridge.Client.Contracts;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClassBridge.Controllers;

// Read by the top search bar (wwwroot/js/cb-ui.js).
[ApiController]
[Authorize]
[Route("api/search")]
public sealed class SearchController(SiteSearchService search) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<List<SearchHit>>> Get([FromQuery(Name = "q")] string? term) =>
        Ok(await search.SearchAsync(User, term));
}
