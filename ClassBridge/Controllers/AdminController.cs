using System.Text;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace ClassBridge.Controllers;

[ApiController]
[Route("api/admin")]
[Authorize(Roles = AppRoles.Admin)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[TypeFilter(typeof(AdminOperationExceptionFilter))]
public sealed class AdminController(AdminService admin, DbFileStore files) : ControllerBase
{
    private string BaseUri => $"{Request.Scheme}://{Request.Host}{Request.PathBase}/";

    [HttpGet("overview")]
    public async Task<ActionResult<AdminOverview>> Overview() => Ok(await admin.GetOverviewAsync(User));

    // ---------------------------------------------------------------- users

    [HttpGet("users")]
    public async Task<ActionResult<AdminUserListResponse>> Users(
        [FromQuery] string? search, [FromQuery] string? role, [FromQuery] string? status, [FromQuery] int page = 1) =>
        Ok(await admin.GetUsersAsync(User, search, role, status, page));

    [HttpGet("users/{id}")]
    public async Task<ActionResult<AdminUserDetails>> UserDetails(string id) => Ok(await admin.GetUserAsync(User, id));

    [HttpPost("users/{id}/disable"), ValidateAntiForgeryToken]
    public async Task<ActionResult<AdminActionResult>> Disable(string id) => Ok(await admin.SetDisabledAsync(User, id, true));

    [HttpPost("users/{id}/enable"), ValidateAntiForgeryToken]
    public async Task<ActionResult<AdminActionResult>> Enable(string id) => Ok(await admin.SetDisabledAsync(User, id, false));

    [HttpPost("users/{id}/unlock"), ValidateAntiForgeryToken]
    public async Task<ActionResult<AdminActionResult>> Unlock(string id) => Ok(await admin.UnlockAsync(User, id));

    [HttpPost("users/{id}/password-reset"), ValidateAntiForgeryToken]
    public async Task<ActionResult<AdminActionResult>> PasswordReset(string id) =>
        Ok(await admin.SendPasswordResetAsync(User, id, BaseUri, HttpContext.RequestAborted));

    [HttpPost("users/{id}/role"), ValidateAntiForgeryToken]
    public async Task<ActionResult<AdminActionResult>> SetRole(string id, [FromBody] SetUserRoleRequest request) =>
        Ok(await admin.SetAccountTypeAsync(User, id, request));

    [HttpPost("users/{id}/admin"), ValidateAntiForgeryToken]
    public async Task<ActionResult<AdminActionResult>> SetAdmin(string id, [FromBody] SetAdminRequest request) =>
        Ok(await admin.SetAdminAsync(User, id, request.IsAdmin));

    [HttpPost("users/{id}/fee-discount"), ValidateAntiForgeryToken]
    public async Task<ActionResult<AdminActionResult>> SetFeeDiscount(string id, [FromBody] SetPlatformFeeDiscountRequest request) =>
        Ok(await admin.SetPlatformFeeDiscountAsync(User, id, request));

    // --------------------------------------------------------------- groups

    [HttpGet("groups")]
    public async Task<ActionResult<AdminGroupListResponse>> Groups(
        [FromQuery] string? search, [FromQuery] string? status, [FromQuery] int page = 1) =>
        Ok(await admin.GetGroupsAsync(User, search, status, page));

    [HttpGet("groups/{id:int}")]
    public async Task<ActionResult<AdminGroupInspection>> InspectGroup(int id) =>
        Ok(await admin.InspectGroupAsync(User, id));

    // Downloads a lesson file for review.
    [HttpGet("materials/{id:int}/file")]
    public async Task<IActionResult> MaterialFile(int id)
    {
        var file = await admin.FindMaterialFileAsync(User, id);
        if (file is not { } f || files.Open(f.Key) is not { } stream) return NotFound();
        return File(stream, string.IsNullOrWhiteSpace(f.ContentType) ? "application/octet-stream" : f.ContentType, f.FileName,
            enableRangeProcessing: true);
    }

    [HttpPost("groups/{id:int}/payout-minimum"), ValidateAntiForgeryToken]
    public async Task<ActionResult<AdminActionResult>> PayoutMinimum(int id, [FromBody] SetPayoutMinimumRequest request) =>
        Ok(await admin.SetPayoutMinimumAsync(User, id, request));

    [HttpPost("groups/{id:int}/suspend"), ValidateAntiForgeryToken]
    public async Task<ActionResult<AdminActionResult>> Suspend(int id, [FromBody] SuspendGroupRequest request) =>
        Ok(await admin.SetGroupSuspendedAsync(User, id, true, request.Reason));

    [HttpPost("groups/{id:int}/reactivate"), ValidateAntiForgeryToken]
    public async Task<ActionResult<AdminActionResult>> Reactivate(int id) =>
        Ok(await admin.SetGroupSuspendedAsync(User, id, false, null));

    // -------------------------------------------------------- organizations

    [HttpGet("organizations")]
    public async Task<ActionResult<List<AdminOrganizationItem>>> Organizations([FromQuery] string? search) =>
        Ok(await admin.GetOrganizationsAsync(User, search));

    [HttpPost("organizations/{id:int}/enable"), ValidateAntiForgeryToken]
    public async Task<ActionResult<AdminActionResult>> EnableOrganization(int id) =>
        Ok(await admin.SetOrganizationActiveAsync(User, id, true));

    [HttpPost("organizations/{id:int}/disable"), ValidateAntiForgeryToken]
    public async Task<ActionResult<AdminActionResult>> DisableOrganization(int id) =>
        Ok(await admin.SetOrganizationActiveAsync(User, id, false));

    // ------------------------------------------------------------- payments

    [HttpGet("payments")]
    public async Task<ActionResult<AdminPaymentListResponse>> Payments([FromQuery] AdminPaymentQuery query) =>
        Ok(await admin.GetPaymentsAsync(User, query));

    [HttpGet("payments.csv")]
    public async Task<IActionResult> PaymentsCsv([FromQuery] AdminPaymentQuery query)
    {
        var csv = await admin.ExportPaymentsCsvAsync(User, query);
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray();
        return File(bytes, "text/csv; charset=utf-8", $"classbridge-payments-{DateTime.UtcNow:yyyyMMdd-HHmm}.csv");
    }

    [HttpGet("payouts")]
    public async Task<ActionResult<AdminPayoutsResponse>> Payouts() => Ok(await admin.GetPayoutsAsync(User));

    [HttpPost("payouts"), ValidateAntiForgeryToken]
    public async Task<ActionResult<AdminActionResult>> RecordPayout([FromBody] RecordPayoutRequest request) =>
        Ok(await admin.RecordPayoutAsync(User, request));

    [HttpGet("providers")]
    public async Task<ActionResult<AdminProvidersResponse>> Providers() => Ok(await admin.GetProvidersAsync(User));

    [HttpPut("providers"), ValidateAntiForgeryToken]
    public async Task<ActionResult<AdminActionResult>> SaveProviders([FromBody] SaveProvidersRequest request) =>
        Ok(await admin.SaveProvidersAsync(User, request));

    // ------------------------------------------------------------------- AI

    [HttpGet("ai")]
    public async Task<ActionResult<AdminAiSettings>> AiSettings() =>
        Ok(await admin.GetAiSettingsAsync(User, HttpContext.RequestAborted));

    [HttpPost("ai/assistant/enable"), ValidateAntiForgeryToken]
    public async Task<ActionResult<AdminActionResult>> EnableAiAssistant() =>
        Ok(await admin.SetAiAssistantAsync(User, true, HttpContext.RequestAborted));

    [HttpPost("ai/assistant/disable"), ValidateAntiForgeryToken]
    public async Task<ActionResult<AdminActionResult>> DisableAiAssistant() =>
        Ok(await admin.SetAiAssistantAsync(User, false, HttpContext.RequestAborted));

    [HttpPut("ai/key"), ValidateAntiForgeryToken]
    public async Task<ActionResult<AdminActionResult>> SaveAiKey([FromBody] SaveAiKeyRequest request) =>
        Ok(await admin.SaveAiKeyAsync(User, request, HttpContext.RequestAborted));

    [HttpDelete("ai/key"), ValidateAntiForgeryToken]
    public async Task<ActionResult<AdminActionResult>> RemoveAiKey() =>
        Ok(await admin.RemoveAiKeyAsync(User, HttpContext.RequestAborted));

    // ---------------------------------------------------------------- audit

    [HttpGet("audit")]
    public async Task<ActionResult<AdminAuditListResponse>> Audit([FromQuery] string? search, [FromQuery] int page = 1) =>
        Ok(await admin.GetAuditAsync(User, search, page));
}

public sealed class AdminOperationExceptionFilter : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        if (context.Exception is not AdminOperationException exception) return;
        var problem = new ProblemDetails
        {
            Status = exception.StatusCode,
            Title = exception.StatusCode switch
            {
                400 => "Invalid request", 401 => "Sign in required", 403 => "Access denied",
                404 => "Not found", 409 => "Conflict", _ => "Request failed"
            },
            Detail = exception.Message
        };
        var result = new ObjectResult(problem) { StatusCode = exception.StatusCode };
        result.ContentTypes.Add("application/problem+json");
        context.Result = result;
        context.ExceptionHandled = true;
    }
}
