using ClassBridge.Services.Ebooks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ClassBridge.Controllers;

// The picture of one ebook page. Students and the teacher's staff are
// checked in EbookService; nothing is cached, so a picture cannot be
// opened again after the student loses access.
[ApiController]
[Authorize]
public sealed class EbooksController(EbookService ebooks) : ControllerBase
{
    [HttpGet("api/ebooks/{ebookId:int}/pages/{pageNumber:int}/image")]
    public async Task<IActionResult> Image(int ebookId, int pageNumber)
    {
        EbookImage? image;

        try
        {
            image = await ebooks.OpenPageImageAsync(User, ebookId, pageNumber);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }

        if (image is null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "private, no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";

        return File(image.Content, image.ContentType);
    }

    // The photo or PDF a student uploaded for one written answer: for that
    // student and for the staff of the ebook.
    [HttpGet("api/ebooks/attempts/{attemptId:int}/fields/{fieldId:int}/file")]
    public async Task<IActionResult> AnswerFile(int attemptId, int fieldId)
    {
        (Stream Content, string ContentType, string Name)? file;

        try
        {
            file = await ebooks.OpenAnswerFileAsync(User, attemptId, fieldId);
        }
        catch (UnauthorizedAccessException)
        {
            return Forbid();
        }

        if (file is null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "private, no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";

        // Shown in the browser; the type was checked from the bytes on upload.
        return File(file.Value.Content, file.Value.ContentType);
    }
}
