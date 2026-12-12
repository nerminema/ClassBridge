using System.ComponentModel.DataAnnotations;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClassBridge.Controllers;

[ApiController]
[Route("api/lessons/{lessonId:int}/bank")]
[Authorize(Roles = AppRoles.Teacher)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class QuestionBankController : ControllerBase
{
    private readonly QuestionBankService _bankService;

    public QuestionBankController(QuestionBankService bankService)
    {
        _bankService = bankService;
    }

    [HttpGet]
    public async Task<ActionResult<QuestionBankResponse>> GetBank(
        int lessonId,
        [FromQuery] QuestionType? type)
    {
        try
        {
            var result = await _bankService.GetBankAsync(
                User,
                lessonId,
                type);

            return result is null ? NotFound() : Ok(result);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    [HttpGet("{itemId:int}")]
    public async Task<ActionResult<BankItemDetails>> GetItem(
        int lessonId,
        int itemId)
    {
        try
        {
            var result = await _bankService.GetItemAsync(
                User,
                lessonId,
                itemId);

            return result is null ? NotFound() : Ok(result);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<ActionResult<BankItemDetails>> CreateItem(
        int lessonId,
        [FromBody] SaveQuestionRequest request)
    {
        try
        {
            var result = await _bankService.CreateItemAsync(
                User,
                lessonId,
                request);

            return result is null
                ? NotFound()
                : StatusCode(StatusCodes.Status201Created, result);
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

    [HttpPut("{itemId:int}")]
    [ValidateAntiForgeryToken]
    public async Task<ActionResult<BankItemDetails>> UpdateItem(
        int lessonId,
        int itemId,
        [FromBody] SaveQuestionRequest request)
    {
        try
        {
            var result = await _bankService.UpdateItemAsync(
                User,
                lessonId,
                itemId,
                request);

            return result is null ? NotFound() : Ok(result);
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

    [HttpDelete("{itemId:int}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteItem(int lessonId, int itemId)
    {
        try
        {
            var deleted = await _bankService.DeleteItemAsync(
                User,
                lessonId,
                itemId);

            return deleted ? NoContent() : NotFound();
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }
    }
}