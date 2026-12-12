using ClassBridge.Configuration;
using Microsoft.Extensions.Options;

namespace ClassBridge.Services;

/// <summary>
/// Sends password reset links. Uses the "PasswordResetEmail" SMTP account when it is
/// configured, otherwise falls back to the normal "EmailSettings" account.
/// </summary>
public interface IPasswordResetEmailSender
{
    Task SendResetLinkAsync(
        string recipientEmail,
        string? fullName,
        string resetLink,
        CancellationToken cancellationToken = default);

    // First email to an account a teacher created: a link to choose a password.
    Task SendInvitationAsync(
        string recipientEmail,
        string? fullName,
        string? invitedBy,
        string setPasswordLink,
        CancellationToken cancellationToken = default);
}

public sealed class PasswordResetEmailSender(
    IOptions<EmailSettings> defaultSettings,
    IConfiguration configuration,
    IWebHostEnvironment environment) : IPasswordResetEmailSender
{
    public const string SectionName = "PasswordResetEmail";

    public Task SendResetLinkAsync(
        string recipientEmail,
        string? fullName,
        string resetLink,
        CancellationToken cancellationToken = default) =>
        EmailService.SendWithAsync(
            Settings(),
            environment,
            recipientEmail,
            "ClassBridge — reset your password",
            EmailTemplates.PasswordReset(fullName, resetLink),
            cancellationToken);

    public Task SendInvitationAsync(
        string recipientEmail,
        string? fullName,
        string? invitedBy,
        string setPasswordLink,
        CancellationToken cancellationToken = default) =>
        EmailService.SendWithAsync(
            Settings(),
            environment,
            recipientEmail,
            "ClassBridge — your parent account is ready",
            EmailTemplates.ParentInvitation(fullName, invitedBy, setPasswordLink),
            cancellationToken);

    private EmailSettings Settings()
    {
        var section = configuration.GetSection(SectionName);

        return section.Exists() &&
               !string.IsNullOrWhiteSpace(section["Username"])
            ? section.Get<EmailSettings>()!
            : defaultSettings.Value;
    }
}
