using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClassBridge.Controllers;

[ApiController]
[Route("api/family")]
[Authorize(Roles = AppRoles.Parent)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[TypeFilter(typeof(ParentOperationExceptionFilter))]
public sealed class FamilyController(
    StudentProgressService progress,
    FamilyPaymentService payments,
    WorkspaceService workspace) : ControllerBase
{
    [HttpGet("reports")]
    public async Task<ActionResult<List<FamilyReport>>> Reports() =>
        Ok((await workspace.ParentPublicationsAsync(User, null))
            .Select(p => new FamilyReport(p.Id, p.Report.Student.Id, p.Report.Month, p.Report.School, p.PublishedUtc, p.Report.Zone))
            .ToList());

    [HttpGet]
    public async Task<ActionResult<List<FamilyChild>>> Get()
    {
        try { return Ok(await progress.GetFamilyAsync(User)); }
        catch (UnauthorizedAccessException) { return Forbid(); }
    }

    [HttpPost("{profileId:int}/groups/{groupId:int}/pay")]
    [ValidateAntiForgeryToken]
    public async Task<ActionResult<FamilyPaymentResult>> PayGroup(int profileId, int groupId) =>
        Ok(await payments.PayGroupAsync(User, profileId, groupId));

    [HttpPost("{profileId:int}/lessons/{lessonId:int}/pay")]
    [ValidateAntiForgeryToken]
    public async Task<ActionResult<FamilyPaymentResult>> PayLesson(int profileId, int lessonId) =>
        Ok(await payments.PayLessonAsync(User, profileId, lessonId));
}
