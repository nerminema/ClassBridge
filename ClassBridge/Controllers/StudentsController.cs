using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace ClassBridge.Controllers;

[ApiController]
[Route("api/students")]
[Authorize(Roles = AppRoles.Teacher)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[TypeFilter(typeof(StudentOperationExceptionFilter))]
public sealed class StudentsController(StudentService students) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<StudentListResponse>> GetStudents(
        [FromQuery] string? search, [FromQuery] int page = 1,
        [FromQuery] bool includeArchived = false, [FromQuery] int? groupId = null) =>
        Ok(await students.GetStudentsAsync(User, search, page, includeArchived, groupId));

    [HttpGet("{id:int}")]
    public async Task<ActionResult<StudentDetailsResponse>> GetStudent(int id) =>
        Ok(await students.GetStudentAsync(User, id));

    [HttpGet("{id:int}/history")]
    public async Task<ActionResult<StudentHistoryResponse>> GetHistory(int id) =>
        Ok(await students.GetHistoryAsync(User, id));

    [HttpGet("antiforgery-token")]
    public IActionResult GetAntiforgeryToken([FromServices] IAntiforgery antiforgery) =>
        Ok(new { token = antiforgery.GetAndStoreTokens(HttpContext).RequestToken });

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<ActionResult<StudentDetailsResponse>> CreateStudent(
        [FromBody] CreateStudentRequest request)
    {
        var student = await students.CreateStudentAsync(User, request);
        return CreatedAtAction(nameof(GetStudent), new { id = student.Id }, student);
    }

    [HttpPut("{id:int}")]
    [ValidateAntiForgeryToken]
    public async Task<ActionResult<StudentDetailsResponse>> UpdateStudent(int id,
        [FromBody] UpdateStudentRequest request) =>
        Ok(await students.UpdateStudentAsync(User, id, request));

    [HttpPost("{id:int}/archive")]
    [ValidateAntiForgeryToken]
    public async Task<ActionResult<StudentDetailsResponse>> ArchiveStudent(int id,
        [FromBody] ChangeStudentStatusRequest request) =>
        Ok(await students.SetArchivedAsync(User, id, true, request));

    [HttpPost("{id:int}/restore")]
    [ValidateAntiForgeryToken]
    public async Task<ActionResult<StudentDetailsResponse>> RestoreStudent(int id,
        [FromBody] ChangeStudentStatusRequest request) =>
        Ok(await students.SetArchivedAsync(User, id, false, request));

    [HttpPost("{id:int}/unflag")]
    [ValidateAntiForgeryToken]
    public async Task<ActionResult<StudentDetailsResponse>> RemoveFlag(int id) =>
        Ok(await students.RemoveFlagAsync(User, id));
}

// TypeFilter constructs this without an extra Program.cs registration.
public sealed class StudentOperationExceptionFilter : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        if (context.Exception is not StudentOperationException exception) return;
        var problem = new ProblemDetails
        {
            Status = exception.StatusCode,
            Title = exception.StatusCode switch
            {
                400 => "Invalid student request", 401 => "Sign in required",
                403 => "Access denied", 404 => "Student not found",
                409 => "Student changed", _ => "Request failed"
            },
            Detail = exception.Message
        };
        var result = new ObjectResult(problem) { StatusCode = exception.StatusCode };
        result.ContentTypes.Add("application/problem+json");
        context.Result = result;
        context.ExceptionHandled = true;
    }
}
