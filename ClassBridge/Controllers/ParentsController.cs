using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace ClassBridge.Controllers;

[ApiController]
[Route("api/parents")]
[Authorize(Roles = AppRoles.Teacher)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[TypeFilter(typeof(ParentOperationExceptionFilter))]
public sealed class ParentsController(ParentService parents) : ControllerBase
{
    private string BaseUri => $"{Request.Scheme}://{Request.Host}{Request.PathBase}/";

    [HttpGet]
    public async Task<ActionResult<ParentListResponse>> GetParents(
        [FromQuery] string? search, [FromQuery] int page = 1) =>
        Ok(await parents.GetParentsAsync(User, search, page));

    [HttpGet("{id}")]
    public async Task<ActionResult<ParentDetailsResponse>> GetParent(string id) =>
        Ok(await parents.GetParentAsync(User, id));

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<ActionResult<CreateParentResponse>> CreateParent([FromBody] CreateParentRequest request) =>
        Ok(await parents.CreateParentAsync(User, request, BaseUri, HttpContext.RequestAborted));

    [HttpPut("{id}")]
    [ValidateAntiForgeryToken]
    public async Task<ActionResult<ParentDetailsResponse>> UpdateParent(string id, [FromBody] SaveParentRequest request) =>
        Ok(await parents.UpdateParentAsync(User, id, request));

    [HttpPost("{id}/invitation")]
    [ValidateAntiForgeryToken]
    public async Task<ActionResult<ResendInvitationResponse>> ResendInvitation(string id) =>
        Ok(await parents.ResendInvitationAsync(User, id, BaseUri, HttpContext.RequestAborted));

    [HttpGet("links")]
    public async Task<ActionResult<ParentLinkListResponse>> GetLinks([FromQuery] string? filter) =>
        Ok(await parents.GetLinksAsync(User, filter));

    [HttpGet("links/options")]
    public async Task<ActionResult<ParentLinkOptionsResponse>> GetLinkOptions() =>
        Ok(await parents.GetLinkOptionsAsync(User));

    [HttpPost("links")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateLink([FromBody] CreateParentLinkRequest request)
    {
        await parents.CreateLinkAsync(User, request);
        return NoContent();
    }

    [HttpPost("links/{studentId:int}/approve")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ApproveLink(int studentId)
    {
        await parents.ApproveLinkAsync(User, studentId);
        return NoContent();
    }

    [HttpPost("links/{studentId:int}/revoke")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RevokeLink(int studentId)
    {
        await parents.RevokeLinkAsync(User, studentId);
        return NoContent();
    }
}

public sealed class ParentOperationExceptionFilter : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        if (context.Exception is not ParentOperationException exception) return;
        var problem = new ProblemDetails
        {
            Status = exception.StatusCode,
            Title = exception.StatusCode switch
            {
                400 => "Invalid parent request", 401 => "Sign in required",
                403 => "Access denied", 404 => "Not found", 409 => "Conflict", _ => "Request failed"
            },
            Detail = exception.Message
        };
        var result = new ObjectResult(problem) { StatusCode = exception.StatusCode };
        result.ContentTypes.Add("application/problem+json");
        context.Result = result;
        context.ExceptionHandled = true;
    }
}
