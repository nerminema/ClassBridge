using ClassBridge.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;

namespace ClassBridge.Services;

public static class EmailServiceRegistration
{
    public static IServiceCollection AddClassBridgeEmail(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<EmailSettings>()
            .Bind(configuration.GetSection(
                EmailSettings.SectionName))
            .Validate(
                s => !s.Enabled ||
                     (!string.IsNullOrWhiteSpace(s.Host) &&
                      s.Port is >= 1 and <= 65535),
                "EmailSettings requires a Host and a valid Port.")
            .Validate(
                s => !s.Enabled ||
                     (!string.IsNullOrWhiteSpace(s.Username) &&
                      !string.IsNullOrWhiteSpace(s.Password)),
                "EmailSettings requires Username and Password.")
            .Validate(
                s => !s.Enabled ||
                     (!string.IsNullOrWhiteSpace(s.SenderEmail) &&
                      MailboxAddress.TryParse(s.SenderEmail, out _) &&
                      !string.IsNullOrWhiteSpace(s.SenderName)),
                "EmailSettings requires a valid SenderEmail and SenderName.")
            .ValidateOnStart();

        services.AddTransient<IEmailService, EmailService>();
        services.AddTransient<IPasswordResetEmailSender, PasswordResetEmailSender>();

        // Password reset links expire after one hour.
        services.Configure<Microsoft.AspNetCore.Identity.DataProtectionTokenProviderOptions>(
            options => options.TokenLifespan = TimeSpan.FromHours(1));

        return services;
    }
}