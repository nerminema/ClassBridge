using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace ClassBridge.Controllers;

// Subjects, terms, staff, the workspace audit log and archived records.
[ApiController]
[Route("api/workspace")]
[Authorize(Roles = AppRoles.Teacher)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[TypeFilter(typeof(WorkspaceOperationExceptionFilter))]
public sealed class WorkspaceController(WorkspaceService workspace) : ControllerBase
{
    [HttpGet("permissions")]
    public async Task<IActionResult> Permissions() => Ok(await workspace.GetPermissionsAsync(User));

    [HttpPut("permissions")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SavePermissions([FromBody] ChangeAssistantAccess change)
    {
        await workspace.SavePermissionsAsync(User, change);
        return NoContent();
    }

    [HttpGet("profile")]
    public async Task<ActionResult<WorkspaceProfile>> GetProfile() =>
        Ok(await workspace.GetProfileAsync(User));

    [HttpPut("profile")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(400_000)]
    public async Task<ActionResult<WorkspaceProfile>> SaveProfile([FromBody] WorkspaceProfile profile) =>
        Ok(await workspace.SaveProfileAsync(User, profile));

    // ---------------------------------------------------------- subjects

    [HttpGet("subjects")]
    public async Task<ActionResult<List<SubjectItem>>> GetSubjects([FromQuery] bool includeArchived = false) =>
        Ok(await workspace.GetSubjectsAsync(User, includeArchived));

    [HttpPost("subjects")]
    [ValidateAntiForgeryToken]
    public async Task<ActionResult<SubjectItem>> CreateSubject([FromBody] SaveSubjectRequest request) =>
        Ok(await workspace.SaveSubjectAsync(User, null, request));

    [HttpPut("subjects/{id:int}")]
    [ValidateAntiForgeryToken]
    public async Task<ActionResult<SubjectItem>> UpdateSubject(int id, [FromBody] SaveSubjectRequest request) =>
        Ok(await workspace.SaveSubjectAsync(User, id, request));

    [HttpPost("subjects/{id:int}/archive")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ArchiveSubject(int id)
    {
        await workspace.SetSubjectArchivedAsync(User, id, true);
        return NoContent();
    }

    [HttpPost("subjects/{id:int}/restore")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RestoreSubject(int id)
    {
        await workspace.SetSubjectArchivedAsync(User, id, false);
        return NoContent();
    }

    // ------------------------------------------------------------- terms

    [HttpGet("terms")]
    public async Task<ActionResult<List<TermItem>>> GetTerms([FromQuery] bool includeArchived = false) =>
        Ok(await workspace.GetTermsAsync(User, includeArchived));

    [HttpPost("terms")]
    [ValidateAntiForgeryToken]
    public async Task<ActionResult<TermItem>> CreateTerm([FromBody] SaveTermRequest request) =>
        Ok(await workspace.SaveTermAsync(User, null, request));

    [HttpPut("terms/{id:int}")]
    [ValidateAntiForgeryToken]
    public async Task<ActionResult<TermItem>> UpdateTerm(int id, [FromBody] SaveTermRequest request) =>
        Ok(await workspace.SaveTermAsync(User, id, request));

    [HttpPost("terms/{id:int}/archive")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ArchiveTerm(int id)
    {
        await workspace.SetTermArchivedAsync(User, id, true);
        return NoContent();
    }

    [HttpPost("terms/{id:int}/restore")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RestoreTerm(int id)
    {
        await workspace.SetTermArchivedAsync(User, id, false);
        return NoContent();
    }

    // ------------------------------------------------------------- staff

    [HttpGet("staff")]
    public async Task<ActionResult<List<StaffMemberItem>>> GetStaff() =>
        Ok(await workspace.GetStaffAsync(User));

    [HttpPost("staff")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AssignStaff([FromBody] AssignStaffRequest request)
    {
        await workspace.AssignStaffAsync(User, request);
        return NoContent();
    }

    [HttpDelete("staff/{userId}/groups/{groupId:int}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UnassignStaff(string userId, int groupId)
    {
        await workspace.UnassignStaffAsync(User, groupId, userId);
        return NoContent();
    }

    [HttpGet("group-form-options")]
    public async Task<ActionResult<GroupFormOptions>> GetGroupFormOptions() =>
        Ok(await workspace.GetGroupFormOptionsAsync(User));

    // ---------------------------------------------------- audit, archive

    [HttpGet("audit")]
    public async Task<ActionResult<WorkspaceAuditListResponse>> GetAudit(
        [FromQuery] string? search, [FromQuery] string? type, [FromQuery] int page = 1) =>
        Ok(await workspace.GetAuditAsync(User, search, type, page));

    [HttpGet("archive")]
    public async Task<ActionResult<ArchivedRecordsResponse>> GetArchived(
        [FromQuery] string? search, [FromQuery] string? type, [FromQuery] int page = 1) =>
        Ok(await workspace.GetArchivedAsync(User, search, type, page));

    [HttpPost("archive/{type}/{id:int}/restore")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Restore(string type, int id)
    {
        await workspace.RestoreAsync(User, type, id);
        return NoContent();
    }
}

public sealed class WorkspaceOperationExceptionFilter : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        if (context.Exception is not WorkspaceOperationException exception) return;

        var result = new ObjectResult(new ProblemDetails
        {
            Status = exception.StatusCode,
            Detail = exception.Message
        })
        { StatusCode = exception.StatusCode };

        result.ContentTypes.Add("application/problem+json");
        context.Result = result;
        context.ExceptionHandled = true;
    }
}
