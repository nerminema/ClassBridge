using System.ComponentModel.DataAnnotations;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ClassBridge.Pages.Account;

// Step 2 of a referrer's first sign-in: choosing their own password. Reached
// only after the email and secret key matched.
[AllowAnonymous]
public class ReferrerPasswordModel(
    ReferralService referrals,
    SignInManager<ApplicationUser> signInManager,
    IDataProtectionProvider dataProtection) : PageModel
{
    [BindProperty]
    public PasswordInput Input { get; set; } = new();

    public async Task<IActionResult> OnGetAsync()
    {
        var ticket = ReferrerStartModel.ReadTicket(Request, dataProtection);
        return ticket is not null && await referrals.IsCurrentAsync(ticket) ? Page() : StartAgain();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var ticket = ReferrerStartModel.ReadTicket(Request, dataProtection);
        if (ticket is null || !await referrals.IsCurrentAsync(ticket)) return StartAgain();
        if (!ModelState.IsValid) return Again();

        var (user, errors) = await referrals.SetPasswordAsync(ticket, Input.Password);
        if (user is null)
        {
            if (errors.Count == 0) return StartAgain();
            foreach (var error in errors) ModelState.AddModelError("Input.Password", error);
            return Again();
        }

        ReferrerStartModel.ForgetTicket(Response);
        await signInManager.SignInAsync(user, isPersistent: false);
        return LocalRedirect("/referrer");
    }

    private IActionResult StartAgain()
    {
        ReferrerStartModel.ForgetTicket(Response);
        return RedirectToPage("/Account/ReferrerStart");
    }

    private PageResult Again()
    {
        // Passwords are never sent back to the browser.
        Input.Password = string.Empty;
        Input.ConfirmPassword = string.Empty;
        return Page();
    }

    public sealed class PasswordInput
    {
        [Required(ErrorMessage = "Enter a password.")]
        [StringLength(100, MinimumLength = 8, ErrorMessage = "Password must be at least 8 characters.")]
        [DataType(DataType.Password)]
        [Display(Name = "New password")]
        public string Password { get; set; } = string.Empty;

        [Required(ErrorMessage = "Confirm your password.")]
        [DataType(DataType.Password)]
        [Display(Name = "Confirm password")]
        [Compare(nameof(Password), ErrorMessage = "Passwords do not match.")]
        public string ConfirmPassword { get; set; } = string.Empty;
    }
}
