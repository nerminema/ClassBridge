using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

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

        var email = Input.Email.Trim();

        var user = await _userManager.FindByEmailAsync(email);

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

        ModelState.AddModelError(
            string.Empty,
            "Unable to sign in. Check your details or try again later.");

        ClearPassword();

        return Page();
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
        [Required(ErrorMessage = "Enter your email address.")]
        [EmailAddress(ErrorMessage = "Enter a valid email address.")]
        [Display(Name = "Email address")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "Enter your password.")]
        [DataType(DataType.Password)]
        [Display(Name = "Password")]
        public string Password { get; set; } = string.Empty;

        [Display(Name = "Remember me")]
        public bool RememberMe { get; set; }
    }
}