using ClassBridge.Client.Layout;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ClassBridge.Pages;

/// <summary>
/// The public landing page, open to everyone. The ClassBridge logo leads here from every
/// page, so signed-in people see it too, with a way back to their dashboard.
/// </summary>
[AllowAnonymous]
public class IndexModel : PageModel
{
    /// <summary>The signed-in person's dashboard, or null for a visitor.</summary>
    public string? Dashboard { get; private set; }

    public void OnGet() =>
        Dashboard = User.Identity?.IsAuthenticated == true ? PortalNavigation.DashboardFor(User) : null;
}
