using ClassBridge.Configuration;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Options;
using MimeKit;


namespace ClassBridge.Services;

public interface IEmailService
{
    Task SendAsync(
        string recipientEmail,
        string subject,
        string htmlBody,
        CancellationToken cancellationToken =
            default);

    Task SendAdminAsync(
        string subject,
        string htmlBody,
        CancellationToken cancellationToken =
            default);
}

public class EmailService : IEmailService
{
    private readonly IWebHostEnvironment environment;
    private readonly EmailSettings settings;

    public EmailService(
        IOptions<EmailSettings> options,
        IWebHostEnvironment environment)
    {
        settings = options.Value;
        this.environment = environment;
    }

    public Task SendAdminAsync(
        string subject,
        string htmlBody,
        CancellationToken cancellationToken =
            default)
    {
        if (string.IsNullOrWhiteSpace(
            settings.AdminEmail))
        {
            return Task.CompletedTask;
        }

        return SendAsync(
            settings.AdminEmail,
            subject,
            htmlBody,
            cancellationToken);
    }

    public Task SendAsync(
        string recipientEmail,
        string subject,
        string htmlBody,
        CancellationToken cancellationToken =
            default) =>
        SendWithAsync(
            settings,
            environment,
            recipientEmail,
            subject,
            htmlBody,
            cancellationToken);

    /// <summary>Sends one HTML email through the SMTP account in <paramref name="settings"/>.</summary>
    public static async Task SendWithAsync(
        EmailSettings settings,
        IWebHostEnvironment environment,
        string recipientEmail,
        string subject,
        string htmlBody,
        CancellationToken cancellationToken =
            default)
    {
        if (string.IsNullOrWhiteSpace(
            recipientEmail))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(
                settings.SenderEmail) ||
            string.IsNullOrWhiteSpace(
                settings.Username) ||
            string.IsNullOrWhiteSpace(
                settings.Password))
        {
            throw new InvalidOperationException(
                "Email settings are incomplete.");
        }

        var message = new MimeMessage();

        message.From.Add(
            new MailboxAddress(
                settings.SenderName,
                settings.SenderEmail));

        message.To.Add(
            MailboxAddress.Parse(
                recipientEmail));

        message.Subject = subject;

        message.Body = new BodyBuilder
        {
            HtmlBody = htmlBody
        }.ToMessageBody();

        using var smtpClient =
            new SmtpClient();

        smtpClient.CheckCertificateRevocation =
            !environment.IsDevelopment();

        await smtpClient.ConnectAsync(
            settings.Host,
            settings.Port,
            settings.UseSsl
                ? SecureSocketOptions.StartTls
                : SecureSocketOptions.None,
            cancellationToken);

        await smtpClient.AuthenticateAsync(
            settings.Username,
            settings.Password,
            cancellationToken);

        await smtpClient.SendAsync(
            message,
            cancellationToken);

        await smtpClient.DisconnectAsync(
            true,
            cancellationToken);
    }
}
