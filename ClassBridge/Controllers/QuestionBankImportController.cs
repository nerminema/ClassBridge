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
public class QuestionBankImportController : ControllerBase
{
    private readonly QuestionBankImportService _importService;

    public QuestionBankImportController(
        QuestionBankImportService importService)
    {
        _importService = importService;
    }

    [HttpGet("template")]
    public IActionResult GetTemplate()
    {
        return File(
            QuestionBankImportService.BuildTemplate(),
            "text/csv; charset=utf-8",
            "question-bank-template.csv");
    }

    // The file travels as base64, a third larger than the file itself.
    [HttpPost("import/file")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(15_000_000)]
    public async Task<ActionResult<BankImportRequest>> ReadFile(
        int lessonId,
        [FromBody] BankFileRequest file)
    {
        try
        {
            var result = await _importService.ReadFileAsync(
                User,
                lessonId,
                file);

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

    [HttpPost("import/preview")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(2_000_000)]
    public async Task<ActionResult<BankImportPreview>> Preview(
        int lessonId,
        [FromBody] BankImportRequest request)
    {
        try
        {
            var result = await _importService.PreviewAsync(
                User,
                lessonId,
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

    [HttpPost("import")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(2_000_000)]
    public async Task<ActionResult<BankImportResult>> Import(
        int lessonId,
        [FromBody] BankImportRequest request)
    {
        try
        {
            var result = await _importService.ImportAsync(
                User,
                lessonId,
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
}