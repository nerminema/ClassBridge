using ClassBridge.Client.Contracts;
using ClassBridge.Client.Services;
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
    // Month: "yyyy-MM". Day and week: any date. Custom: From to To.
    [BindProperty(SupportsGet = true)] public string? Kind { get; set; }
    [BindProperty(SupportsGet = true)] public string? Period { get; set; }
    [BindProperty(SupportsGet = true)] public string? Day { get; set; }
    [BindProperty(SupportsGet = true)] public string? From { get; set; }
    [BindProperty(SupportsGet = true)] public string? To { get; set; }
    [BindProperty] public string? Token { get; set; }
    [BindProperty] public string? Note { get; set; }
    [TempData] public string? Notice { get; set; }
    public List<ReportOption> Students { get; private set; } = [];
    public MonthlyPreview? Preview { get; private set; }

    public static readonly string[] Kinds = ["day", "week", "month", "custom"];

    // The chosen period as a start date and, for anything but a whole month, a last day.
    private bool Resolve(out DateOnly start, out DateOnly? last)
    {
        start = default;
        last = null;
        static bool Date(string? text, out DateOnly date) => DateOnly.TryParseExact(text, "yyyy-MM-dd",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out date) && date.Year is >= 1900 and <= 9998;

        switch (Kind)
        {
            case "day":
                if (!Date(Day, out start)) return false;
                last = start;
                return true;
            case "week":
                if (!Date(Day, out var picked)) return false;
                (start, var end) = ReportPeriod.WeekOf(picked);
                last = end;
                return true;
            case "custom":
                if (!Date(From, out start) || !Date(To, out var to)) return false;
                last = to;
                return to >= start && to.DayNumber - start.DayNumber < ReportPeriod.MaxDays;
            default:
                return DateOnly.TryParseExact(Period + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out start) && start.Year is >= 1900 and <= 9998;
        }
    }

    public async Task<IActionResult> OnGetAsync()
    {
        try
        {
            var options = await workspace.MonthlyOptionsAsync(User);
            Students = options.Students;
            if (!Kinds.Contains(Kind)) Kind = "month";
            Period ??= options.Month.ToString("yyyy-MM", CultureInfo.InvariantCulture);
            Day ??= DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (!Resolve(out var start, out var last)) ModelState.AddModelError("", "Choose a valid period (a custom range can be at most 366 days).");
            if (ModelState.IsValid && StudentId is int student)
            {
                Preview = await workspace.PreviewMonthlyAsync(User, student, start, last);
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
            !Resolve(out var start, out var last)) return BadRequest();
        try
        {
            var receipt = await workspace.PublishMonthlyAsync(User, student, start, Token, Note, last);
            Notice = "Published to the parent portal. Notifications follow the parent’s preferences.";
            if (!await NotifyAsync(receipt)) Notice = "Report published. Notification could not be confirmed.";
            return RedirectToPage(new { StudentId, Kind, Period, Day, From, To });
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

    // Publishes the chosen period for every active student who has a confirmed parent, and tells
    // each parent and student. A student whose report is already up to date is left as it is.
    public async Task<IActionResult> OnPostAllAsync()
    {
        if (!Resolve(out var start, out var last)) return BadRequest();
        try
        {
            var options = await workspace.MonthlyOptionsAsync(User);
            int published = 0, current = 0, noParent = 0, failed = 0;
            foreach (var student in options.Students)
            {
                try
                {
                    var preview = await workspace.PreviewMonthlyAsync(User, student.Id, start, last);
                    if (preview.Recipient == null) { noParent++; continue; }
                    var receipt = await workspace.PublishMonthlyAsync(User, student.Id, start, preview.Token,
                        preview.Report.Note, last);
                    published++;
                    await NotifyAsync(receipt);
                }
                catch (WorkspaceOperationException ex) when (ex.StatusCode == 409) { current++; }
                catch (WorkspaceOperationException ex)
                {
                    failed++;
                    logger.LogWarning(ex, "Bulk report failed for student {Id}", student.Id);
                }
            }
            Notice = $"Published {published} report{(published == 1 ? "" : "s")} for {ReportPeriod.Label(start, last)} and notified the parents and students." +
                (current > 0 ? $" {current} already up to date." : "") +
                (noParent > 0 ? $" {noParent} skipped: no confirmed parent." : "") +
                (failed > 0 ? $" {failed} failed." : "");
            return RedirectToPage(new { Kind, Period, Day, From, To });
        }
        catch (WorkspaceOperationException ex) { return StatusCode(ex.StatusCode); }
    }

    private async Task<bool> NotifyAsync(MonthlyReceipt receipt)
    {
        try
        {
            var period = receipt.Month ?? "the period";
            await notifications.CreateAsync(receipt.WorkspaceId, receipt.ParentId, NotificationType.Report,
                $"Report available: {period}", $"The {period} report for your child is ready. Open it to see the grades, attendance and the teacher's note.",
                $"/family/reports/{receipt.Id}");

            // The student is told too; a missing student notice never fails the publication.
            if (!string.IsNullOrEmpty(receipt.ChildId))
            {
                try
                {
                    await notifications.CreateAsync(receipt.WorkspaceId, receipt.ChildId, NotificationType.Report,
                        $"Your report is ready: {period}", $"Your {period} report was published for your parent. You can review your results in your reports.",
                        "/student/reports");
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Student notification failed for publication {Id}", receipt.Id);
                }
            }
            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Notification failed for publication {Id}", receipt.Id);
            return false;
        }
    }
}
