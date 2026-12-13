using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ClassBridge.Pages.Reports;

[Authorize(Roles = AppRoles.Parent)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class FamilyModel(WorkspaceService workspace) : PageModel
{
    public List<PublishedReport> Items { get; private set; } = [];
    public async Task<IActionResult> OnGetAsync([FromRoute] int? id)
    {
        try
        {
            Items = await workspace.ParentPublicationsAsync(User, id);
            return Page();
        }
        catch (WorkspaceOperationException ex) { return StatusCode(ex.StatusCode); }
    }
}
