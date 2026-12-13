using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using System.Globalization;

namespace ClassBridge.Pages.Reports;

[Authorize(Roles = AppRoles.Teacher)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class MonthlyModel(WorkspaceService workspace, NotificationService notifications,
    ILogger<MonthlyModel> logger) : PageModel
{
    [BindProperty(SupportsGet = true)] public int? StudentId { get; set; }
    [BindProperty(SupportsGet = true)] public string? Period { get; set; }
    [BindProperty] public string? Token { get; set; }
    [BindProperty] public string? Note { get; set; }
    [TempData] public string? Notice { get; set; }
    public List<ReportOption> Students { get; private set; } = [];
    public MonthlyPreview? Preview { get; private set; }

    private bool Parse(out DateOnly month) => DateOnly.TryParseExact(Period + "-01", "yyyy-MM-dd",
        CultureInfo.InvariantCulture, DateTimeStyles.None, out month) && month.Year is >= 1900 and <= 9998;

    public async Task<IActionResult> OnGetAsync()
    {
        try
        {
            var options = await workspace.MonthlyOptionsAsync(User);
            Students = options.Students;
            Period ??= options.Month.ToString("yyyy-MM", CultureInfo.InvariantCulture);
            if (!Parse(out var month)) ModelState.AddModelError("", "Choose a valid month.");
            if (ModelState.IsValid && StudentId is int student)
            {
                Preview = await workspace.PreviewMonthlyAsync(User, student, month);
                Token = Preview.Token;
                Note = Preview.Report.Note;
            }
            return Page();
        }
        catch (WorkspaceOperationException ex) { return StatusCode(ex.StatusCode); }
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid || StudentId is not int student || string.IsNullOrEmpty(Token) ||
            !Parse(out var month)) return BadRequest();
        try
        {
            var receipt = await workspace.PublishMonthlyAsync(User, student, month, Token, Note);
            Notice = "Published to the parent portal. Notifications follow the parent’s preferences.";
            try
            {
                await notifications.CreateAsync(receipt.WorkspaceId, receipt.ParentId, NotificationType.General,
                    "Monthly report available", "Sign in to ClassBridge and open Teacher reports to review the latest publication.",
                    $"/family/reports/{receipt.Id}");
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Notification failed for publication {Id}", receipt.Id);
                Notice = "Report published. Notification could not be confirmed.";
            }
            return RedirectToPage(new { StudentId, Period });
        }
        catch (WorkspaceOperationException ex) when (ex.StatusCode is 400 or 409)
        {
            // Discard the stale hidden token, retaining the teacher's draft for review.
            var draft = Note;
            ModelState.Clear();
            var page = await OnGetAsync();
            Note = draft;
            ModelState.AddModelError("", ex.Message);
            return page;
        }
        catch (WorkspaceOperationException ex) { return StatusCode(ex.StatusCode); }
    }
}
