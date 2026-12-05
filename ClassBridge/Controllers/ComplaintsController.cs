using System.ComponentModel.DataAnnotations;
using ClassBridge.Client.Contracts;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClassBridge.Controllers;

// Open to every signed-in user. The service decides what each role can do:
// teachers manage complaints, students and parents send and follow their own.
[ApiController]
[Route("api/complaints")]
[Authorize]
public sealed class ComplaintsController : ControllerBase
{
    private readonly ComplaintService _complaints;

    public ComplaintsController(ComplaintService complaints)
    {
        _complaints = complaints;
    }

    [HttpGet]
    public Task<IActionResult> GetAll(
        [FromQuery] ComplaintStatus? status,
        [FromQuery] int page = 1)
    {
        return RunAsync(async () =>
            Ok(await _complaints.GetComplaintsAsync(User, status, page)));
    }

    [HttpGet("recipients")]
    public Task<IActionResult> GetRecipients()
    {
        return RunAsync(async () =>
            Ok(await _complaints.GetRecipientsAsync(User)));
    }

    [HttpGet("{id:int}")]
    public Task<IActionResult> Get(int id)
    {
        return RunAsync(async () =>
        {
            var complaint = await _complaints.GetComplaintAsync(User, id);

            return complaint is null ? NotFound() : Ok(complaint);
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Submit([FromBody] SubmitComplaintRequest request)
    {
        return RunAsync(async () =>
            Ok(await _complaints.SubmitComplaintAsync(User, request)));
    }

    [HttpPut("{id:int}/status")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> UpdateStatus(
        int id,
        [FromBody] UpdateComplaintStatusRequest request)
    {
        return RunAsync(async () =>
        {
            var complaint = await _complaints.UpdateStatusAsync(User, id, request);

            return complaint is null ? NotFound() : Ok(complaint);
        });
    }

    private async Task<IActionResult> RunAsync(
        Func<Task<IActionResult>> action)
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