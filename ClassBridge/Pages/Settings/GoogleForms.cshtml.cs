using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace ClassBridge.Pages.Settings;

[Authorize(Roles = AppRoles.Teacher)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class GoogleFormsModel(IConfiguration config, IDbContextFactory<ApplicationDbContext> factory) : PageModel
{
    public bool Enabled => TeacherGoogle.Enabled(config);
    public string? Email { get; private set; }
    private string TeacherId => User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    public async Task OnGetAsync()
    {
        await using var db = await factory.CreateDbContextAsync();
        Email = await db.TeacherGoogleConnections.Where(x => x.TeacherId == TeacherId)
            .Select(x => x.Email).SingleOrDefaultAsync();
    }

    public IActionResult OnPostConnect()
    {
        if (!Enabled || !Request.IsHttps) return RedirectToPage();
        var properties = new AuthenticationProperties { RedirectUri = TeacherGoogle.Page };
        properties.Items["teacher"] = TeacherId;
        return Challenge(properties, TeacherGoogle.Scheme);
    }

    public async Task<IActionResult> OnPostDisconnectAsync()
    {
        await using var db = await factory.CreateDbContextAsync();
        await db.TeacherGoogleConnections.Where(x => x.TeacherId == TeacherId).ExecuteDeleteAsync();
        return RedirectToPage();
    }
}
