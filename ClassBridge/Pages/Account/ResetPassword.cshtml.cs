using System.ComponentModel.DataAnnotations;
using System.Text;
using ClassBridge.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.WebUtilities;

namespace ClassBridge.Pages.Account;

[AllowAnonymous]
public sealed class ResetPasswordModel(UserManager<ApplicationUser> users) : PageModel
{
    [BindProperty]
    public ResetInput Input { get; set; } = new();

    public bool LinkInvalid { get; private set; }

    public bool Done { get; private set; }

    public void OnGet(string? email, string? code)
    {
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(code))
        {
            LinkInvalid = true;
            return;
        }

        Input.Email = email;
        Input.Code = code;
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid)
        {
            ClearPasswords();
            return Page();
        }

        string token;
        try
        {
            token = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(Input.Code));
        }
        catch (FormatException)
        {
            LinkInvalid = true;
            return Page();
        }

        var user = await users.FindByEmailAsync(Input.Email.Trim());

        if (user is null)
        {
            // Do not reveal that the account does not exist.
            LinkInvalid = true;
            return Page();
        }

        var result = await users.ResetPasswordAsync(user, token, Input.Password);

        if (result.Succeeded)
        {
            // A reset proves ownership of the mailbox, so clear any lockout.
            await users.SetLockoutEndDateAsync(user, null);
            await users.ResetAccessFailedCountAsync(user);

            // The link arrived by email, so the address is proven.
            if (!user.EmailConfirmed)
            {
                user.EmailConfirmed = true;
                await users.UpdateAsync(user);
            }

            // They chose this password themselves, so it is no longer temporary.
            await users.RemoveClaimAsync(user,
                new System.Security.Claims.Claim(ClassBridge.Services.StaffClaims.TempPassword, "1"));

            Done = true;
            return Page();
        }

        if (result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.InvalidToken)))
        {
            LinkInvalid = true;
            return Page();
        }

        foreach (var error in result.Errors)
            ModelState.AddModelError(string.Empty, error.Description);

        ClearPasswords();
        return Page();
    }

    private void ClearPasswords()
    {
        ModelState.Remove("Input.Password");
        ModelState.Remove("Input.ConfirmPassword");
        Input.Password = string.Empty;
        Input.ConfirmPassword = string.Empty;
    }

    public sealed class ResetInput
    {
        [Required]
        [EmailAddress]
        public string Email { get; set; } = string.Empty;

        [Required]
        public string Code { get; set; } = string.Empty;

        [Required(ErrorMessage = "Enter a new password.")]
        [StringLength(100, MinimumLength = 8, ErrorMessage = "Use at least 8 characters.")]
        [DataType(DataType.Password)]
        [Display(Name = "New password")]
        public string Password { get; set; } = string.Empty;

        [Required(ErrorMessage = "Repeat the new password.")]
        [DataType(DataType.Password)]
        [Compare(nameof(Password), ErrorMessage = "The passwords do not match.")]
        [Display(Name = "Confirm new password")]
        public string ConfirmPassword { get; set; } = string.Empty;
    }
}
