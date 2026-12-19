using System.ComponentModel.DataAnnotations;
using ClassBridge.Client.Contracts;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClassBridge.Controllers;

// Open to every signed-in user. The service decides what each role can see:
// teachers see their own conversations, students and parents only theirs.
[ApiController]
[Route("api/conversations")]
[Authorize]
public sealed class ConversationsController : ControllerBase
{
    private readonly ConversationService _conversations;

    public ConversationsController(ConversationService conversations)
    {
        _conversations = conversations;
    }

    [HttpGet]
    public Task<IActionResult> GetAll()
    {
        return RunAsync(async () =>
            Ok(await _conversations.GetConversationsAsync(User)));
    }

    [HttpGet("recipients")]
    public Task<IActionResult> GetRecipients()
    {
        return RunAsync(async () =>
            Ok(await _conversations.GetRecipientsAsync(User)));
    }

    [HttpGet("{id:int}")]
    public Task<IActionResult> Get(int id)
    {
        return RunAsync(async () =>
        {
            var conversation = await _conversations.GetConversationAsync(User, id);

            return conversation is null ? NotFound() : Ok(conversation);
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Start([FromBody] StartConversationRequest request)
    {
        return RunAsync(async () =>
            Ok(await _conversations.StartConversationAsync(User, request)));
    }

    [HttpGet("family-staff")]
    public Task<IActionResult> GetFamilyStaff()
    {
        return RunAsync(async () =>
            Ok(await _conversations.GetFamilyStaffAsync(User)));
    }

    [HttpPost("family-staff")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> MessageStaff([FromBody] StartConversationRequest request)
    {
        return RunAsync(async () =>
            Ok(await _conversations.MessageStaffAsync(User, request)));
    }

    [HttpPost("{id:int}/messages")]
    [ValidateAntiForgeryToken]
    public Task<IActionResult> Send(
        int id,
        [FromBody] SendMessageRequest request)
    {
        return RunAsync(async () =>
        {
            var message = await _conversations.SendMessageAsync(User, id, request);

            return message is null ? NotFound() : Ok(message);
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