using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace ClassBridge.Pages.Account;

[AllowAnonymous]
public class LoginModel : PageModel
{
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ApplicationDbContext _db;

    public LoginModel(
        SignInManager<ApplicationUser> signInManager,
        UserManager<ApplicationUser> userManager,
        ApplicationDbContext db)
    {
        _signInManager = signInManager;
        _userManager = userManager;
        _db = db;
    }

    [BindProperty]
    public LoginInput Input { get; set; } = new();

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public IActionResult OnGet()
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return LocalRedirect(GetDestination(User));
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid)
        {
            // Keep the validation errors (e.g. "Enter your password.") here;
            // ClearPassword() would remove them from ModelState.
            Input.Password = string.Empty;
            return Page();
        }

        var identifier = Input.Identifier.Trim();
        var byPhone = !identifier.Contains('@');

        var user = byPhone
            ? await FindByPhoneAsync(identifier)
            : await _userManager.FindByEmailAsync(identifier);

        if (user is { IsDisabled: true })
        {
            ModelState.AddModelError(
                string.Empty,
                "This account has been disabled. Contact ClassBridge support.");

            ClearPassword();
            return Page();
        }

        if (user is not null && await OrganizationAccess.IsSwitchedOffAsync(_db, user.Id))
        {
            ModelState.AddModelError(
                string.Empty,
                "This organization is switched off. Contact ClassBridge.");

            ClearPassword();
            return Page();
        }

        if (user is not null)
        {
            var result = await _signInManager.PasswordSignInAsync(
                user,
                Input.Password,
                isPersistent: Input.RememberMe,
                lockoutOnFailure: true);

            if (result.Succeeded)
            {
                var principal =
                    await _signInManager.CreateUserPrincipalAsync(user);

                return LocalRedirect(GetDestination(principal));
            }
        }

        // The same words whether the number is unknown, shared or the password
        // is wrong, so this page never says which numbers have accounts.
        ModelState.AddModelError(
            string.Empty,
            byPhone
                ? "Unable to sign in with this number. Check it and your password, or use your email address."
                : "Unable to sign in. Check your details or try again later.");

        ClearPassword();

        return Page();
    }

    // A phone number signs in only when exactly one account has it. Numbers are
    // not verified or unique, so a shared one has to use the email address.
    private async Task<ApplicationUser?> FindByPhoneAsync(string phone)
    {
        var key = PhoneKey(phone);

        if (key.Length < 8)
        {
            return null;
        }

        var candidates = await _db.Users
            .Where(u => u.PhoneNumber != null
                && u.PhoneNumber
                    .Replace(" ", "")
                    .Replace("-", "")
                    .Replace("(", "")
                    .Replace(")", "")
                    .Replace("+", "")
                    .EndsWith(key))
            .ToListAsync();

        var matches = candidates.Where(u => PhoneKey(u.PhoneNumber) == key).ToList();

        return matches.Count == 1 ? matches[0] : null;
    }

    // The last ten digits, so 010…, +2010… and Arabic keyboard digits all match.
    private static string PhoneKey(string? phone)
    {
        var digits = string.Concat(
            (phone ?? string.Empty).Where(char.IsDigit).Select(c => (int)char.GetNumericValue(c)));

        return digits.Length > 10 ? digits[^10..] : digits;
    }

    private string GetDestination(ClaimsPrincipal principal)
    {
        if (principal.IsInRole(AppRoles.Teacher))
        {
            return "/teacher/dashboard";
        }

        if (Url.IsLocalUrl(ReturnUrl) && ReturnUrl is not ("/" or "~/"))
        {
            return ReturnUrl!;
        }

        if (principal.IsInRole(AppRoles.Admin))
        {
            return "/admin";
        }

        if (principal.IsInRole(AppRoles.Organization) ||
            principal.IsInRole(AppRoles.OrganizationManager))
        {
            return "/organization/dashboard";
        }

        if (principal.IsInRole(AppRoles.Assistant))
        {
            return "/assistant/dashboard";
        }

        if (principal.IsInRole(AppRoles.Student))
        {
            return "/student/dashboard";
        }

        if (principal.IsInRole(AppRoles.Parent))
        {
            return "/parent/dashboard";
        }

        if (principal.IsInRole(AppRoles.Referrer))
        {
            return "/referrer";
        }

        return "/account/access-denied";
    }

    private void ClearPassword()
    {
        ModelState.Remove("Input.Password");
        Input.Password = string.Empty;
    }

    public sealed class LoginInput
    {
        [Required(ErrorMessage = "Enter your email or phone number.")]
        [StringLength(256)]
        [Display(Name = "Email or phone number")]
        public string Identifier { get; set; } = string.Empty;

        [Required(ErrorMessage = "Enter your password.")]
        [DataType(DataType.Password)]
        [Display(Name = "Password")]
        public string Password { get; set; } = string.Empty;

        [Display(Name = "Remember me")]
        public bool RememberMe { get; set; }
    }
}