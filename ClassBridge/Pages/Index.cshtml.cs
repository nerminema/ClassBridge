using ClassBridge.Client.Layout;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ClassBridge.Pages;

/// <summary>The public landing page. Signed-in people go straight to their dashboard.</summary>
[AllowAnonymous]
public class IndexModel : PageModel
{
    public IActionResult OnGet() =>
        User.Identity?.IsAuthenticated == true
            ? LocalRedirect(PortalNavigation.DashboardFor(User))
            : Page();
}
