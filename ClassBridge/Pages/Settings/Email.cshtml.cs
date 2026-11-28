using ClassBridge.Configuration;
using ClassBridge.Data;
using ClassBridge.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace ClassBridge.Pages.Settings;

[Authorize(Roles = AppRoles.Teacher)]
[ResponseCache(
    NoStore = true,
    Location = ResponseCacheLocation.None)]
public sealed class EmailModel(
    UserManager<ApplicationUser> users,
    IEmailService email,
    IOptions<EmailSettings> settings,
    ILogger<EmailModel> logger) : PageModel
{
    public string? Destination { get; private set; }

    public bool Enabled => settings.Value.Enabled;

    public bool CanSend =>
        Enabled &&
        !string.IsNullOrWhiteSpace(Destination);

    [TempData]
    public string? SuccessMessage { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        var user = await LoadRecipientAsync();

        if (user is null)
            return Challenge();

        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var user = await LoadRecipientAsync();

        if (user is null)
            return Challenge();

        if (!CanSend)
        {
            ModelState.AddModelError(
                string.Empty,
                Enabled
                    ? "Your account needs an email address before testing."
                    : "Email sending is disabled.");

            return Page();
        }

        try
        {
            await email.SendAsync(
                Destination!,
                "ClassBridge — email connection test",
                EmailTemplates.TestMessage(user.FullName),
                HttpContext.RequestAborted);

            SuccessMessage =
                "SMTP accepted your test email. " +
                "Check your inbox and spam folder.";

            return RedirectToPage();
        }
        catch (OperationCanceledException)
            when (HttpContext.RequestAborted.IsCancellationRequested)
        {
            throw;
        }
        catch (MailKit.Security.AuthenticationException exception)
        {
            logger.LogWarning(
                exception,
                "SMTP authentication failed.");

            ModelState.AddModelError(
                string.Empty,
                "Email authentication failed. Check the SMTP username and app password.");
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "ClassBridge SMTP test failed.");

            ModelState.AddModelError(
                string.Empty,
                "The email test failed. Check the server output for details.");
        }

        return Page();
    }

    private async Task<ApplicationUser?> LoadRecipientAsync()
    {
        var user = await users.GetUserAsync(User);

        Destination = user?.Email;

        return user;
    }
}