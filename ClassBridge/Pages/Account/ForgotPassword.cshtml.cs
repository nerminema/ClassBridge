using System.ComponentModel.DataAnnotations;
using System.Text;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.WebUtilities;

namespace ClassBridge.Pages.Account;

[AllowAnonymous]
public sealed class ForgotPasswordModel(
    UserManager<ApplicationUser> users,
    IPasswordResetEmailSender sender,
    ILogger<ForgotPasswordModel> logger) : PageModel
{
    [BindProperty]
    [Required(ErrorMessage = "Enter your email address.")]
    [EmailAddress(ErrorMessage = "Enter a valid email address.")]
    [Display(Name = "Email address")]
    public string Email { get; set; } = string.Empty;

    public bool Sent { get; private set; }

    public void OnGet(string? email)
    {
        Email = email ?? string.Empty;
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid)
            return Page();

        var user = await users.FindByEmailAsync(Email.Trim());

        // Same answer whether or not the account exists, so the page
        // cannot be used to discover which emails are registered.
        if (user?.Email is not null)
        {
            var token = await users.GeneratePasswordResetTokenAsync(user);
            var code = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));

            var link = Url.Page(
                "/Account/ResetPassword",
                pageHandler: null,
                values: new { email = user.Email, code },
                protocol: Request.Scheme)!;

            try
            {
                await sender.SendResetLinkAsync(
                    user.Email, user.FullName, link, HttpContext.RequestAborted);
            }
            catch (OperationCanceledException)
                when (HttpContext.RequestAborted.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Sending the password reset email failed.");

                ModelState.AddModelError(
                    string.Empty,
                    "We could not send the email right now. Please try again in a few minutes.");

                return Page();
            }
        }

        Sent = true;
        return Page();
    }
}
