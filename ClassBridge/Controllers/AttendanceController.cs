using System.ComponentModel.DataAnnotations;
using ClassBridge.Client.Contracts;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClassBridge.Controllers;

[ApiController]
[Route("api/attendance")]
[Authorize]
public class AttendanceController : ControllerBase
{
    private readonly AttendanceService _attendance;

    public AttendanceController(AttendanceService attendance)
    {
        _attendance = attendance;
    }

    [HttpGet("clock")]
    public Task<IActionResult> GetClock() =>
        RunAsync(async () => Ok(await _attendance.GetClockAsync(User)));

    [HttpGet("groups")]
    public Task<IActionResult> GetGroups(CancellationToken cancellationToken) =>
        RunAsync(async () =>
            Ok(await _attendance.GetGroupsAsync(User, cancellationToken)));

    [HttpGet("sessions")]
    public Task<IActionResult> GetSessions(
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        [FromQuery] int? groupId,
        CancellationToken cancellationToken) =>
        RunAsync(async () =>
            Ok(await _attendance.GetSessionsAsync(
                User, from, to, groupId, cancellationToken)));

    [HttpGet("sessions/{sessionId:int}/register")]
    public Task<IActionResult> GetRegister(
        int sessionId,
        CancellationToken cancellationToken) =>
        RunAsync(async () =>
        {
            var register = await _attendance.GetRegisterAsync(
                User, sessionId, cancellationToken);

            return register is null ? NotFound() : Ok(register);
        });

    [HttpPut("sessions/{sessionId:int}/register")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> SaveRegister(
        int sessionId,
        [FromBody] SaveAttendanceRequest request,
        CancellationToken cancellationToken) =>
        RunAsync(async () =>
        {
            var register = await _attendance.SaveRegisterAsync(
                User, sessionId, request, cancellationToken);

            return register is null ? NotFound() : Ok(register);
        });

    [HttpGet("history")]
    public Task<IActionResult> GetHistory(
        [FromQuery] int? groupId,
        [FromQuery] int? studentId,
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        [FromQuery] int page = 1,
        CancellationToken cancellationToken = default) =>
        RunAsync(async () =>
            Ok(await _attendance.GetHistoryAsync(
                User, groupId, studentId, from, to, page, cancellationToken)));

    [HttpPut("records/{recordId:int}")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Correct(
        int recordId,
        [FromBody] CorrectAttendanceRequest request,
        CancellationToken cancellationToken) =>
        RunAsync(async () =>
        {
            var item = await _attendance.CorrectAsync(
                User, recordId, request, cancellationToken);

            return item is null ? NotFound() : Ok(item);
        });

    [HttpGet("records/{recordId:int}/changes")]
    public Task<IActionResult> GetChanges(
        int recordId,
        CancellationToken cancellationToken) =>
        RunAsync(async () =>
        {
            var changes = await _attendance.GetChangesAsync(
                User, recordId, cancellationToken);

            return changes is null ? NotFound() : Ok(changes);
        });

    [HttpGet("summary")]
    public Task<IActionResult> GetSummary(
        [FromQuery] int? groupId,
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        CancellationToken cancellationToken) =>
        RunAsync(async () =>
            Ok(await _attendance.GetSummaryAsync(
                User, groupId, from, to, cancellationToken)));

    private async Task<IActionResult> RunAsync(Func<Task<IActionResult>> action)
    {
        try
        {
            return await action();
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
        catch (ValidationException exception)
        {
            return Problem(
                detail: exception.Message,
                statusCode: StatusCodes.Status400BadRequest);
        }
    }
}