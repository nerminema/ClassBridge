using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using ClassBridge.Client.Layout;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ClassBridge.Pages.Account;

// Step 1 of a referrer's first sign-in: the email and secret key must match an
// account an admin created. Step 2 is ReferrerPassword.
[AllowAnonymous]
public class ReferrerStartModel(ReferralService referrals, IDataProtectionProvider dataProtection) : PageModel
{
    private const string Cookie = "cb.referrer-setup";
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    [BindProperty]
    public StartInput Input { get; set; } = new();

    public IActionResult OnGet() =>
        User.Identity?.IsAuthenticated == true ? LocalRedirect(PortalNavigation.DashboardFor(User)) : Page();

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid) return Again();

        var ticket = await referrals.CheckKeyAsync(Input.Email, Input.SecretKey);

        // The same answer for every mismatch, so it does not say which emails exist.
        if (ticket is null)
        {
            ModelState.AddModelError(string.Empty,
                "That email and secret key do not match. Ask ClassBridge for a new key if yours was already used.");
            return Again();
        }

        // The match is carried to the next step in a short-lived, sealed cookie.
        Response.Cookies.Append(Cookie, Protector(dataProtection).Protect(JsonSerializer.Serialize(ticket), Lifetime),
            new CookieOptions
            {
                HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict,
                Path = "/account", MaxAge = Lifetime, IsEssential = true
            });
        return RedirectToPage("/Account/ReferrerPassword");
    }

    public static ReferralService.SetupTicket? ReadTicket(HttpRequest request, IDataProtectionProvider dataProtection)
    {
        if (request.Cookies[Cookie] is not { } value) return null;
        try
        {
            return JsonSerializer.Deserialize<ReferralService.SetupTicket>(Protector(dataProtection).Unprotect(value));
        }
        catch (Exception exception) when (exception is System.Security.Cryptography.CryptographicException or JsonException)
        {
            return null;
        }
    }

    public static void ForgetTicket(HttpResponse response) =>
        response.Cookies.Delete(Cookie, new CookieOptions { Path = "/account", Secure = true });

    private static ITimeLimitedDataProtector Protector(IDataProtectionProvider dataProtection) =>
        dataProtection.CreateProtector("ClassBridge.ReferrerSetup").ToTimeLimitedDataProtector();

    private PageResult Again()
    {
        // The key is never sent back to the browser.
        ModelState.Remove("Input.SecretKey.Value");
        Input.SecretKey = string.Empty;
        return Page();
    }

    public sealed class StartInput
    {
        [Required(ErrorMessage = "Enter your email address.")]
        [EmailAddress(ErrorMessage = "Enter a valid email address.")]
        [Display(Name = "Email address")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "Enter the secret key you were given.")]
        [StringLength(64)]
        [DataType(DataType.Password)]
        [Display(Name = "Secret key")]
        public string SecretKey { get; set; } = string.Empty;
    }
}
