using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ClassBridge.Pages.Reports;

[Authorize(Roles = AppRoles.Teacher)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AcademicModel(WorkspaceService workspace) : PageModel
{
    [BindProperty(SupportsGet = true)] public int? GroupId { get; set; }
    [BindProperty(SupportsGet = true)] public int? StudentId { get; set; }
    [BindProperty(SupportsGet = true)] public DateOnly? From { get; set; }
    [BindProperty(SupportsGet = true)] public DateOnly? To { get; set; }
    public AcademicReport? Report { get; private set; }
    public static string Pct(decimal? value) => value is null ? "—" : $"{value:0.#}%";

    public async Task<IActionResult> OnGetAsync(bool excel, CancellationToken stop)
    {
        if (!ModelState.IsValid) return BadRequest("Invalid filters.");
        try
        {
            Report = await workspace.GetAcademicReportAsync(User, GroupId, StudentId, From, To, stop);
            if (excel) return File(AcademicWorkbook.Create(Report),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "ClassBridge-Academic.xlsx");
            return Page();
        }
        catch (WorkspaceOperationException ex)
        {
            if (ex.StatusCode == 400 && !excel)
            {
                ModelState.AddModelError("", ex.Message);
                return Page();
            }
            return StatusCode(ex.StatusCode);
        }
    }
}
