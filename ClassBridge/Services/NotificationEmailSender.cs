using System.Net;
using ClassBridge.Client.Contracts;
using ClassBridge.Data;
using ClassBridge.Models;

namespace ClassBridge.Services;

// Sends one notification email and records the result on the delivery.
// It never throws because of a sending problem: the failure is saved on
// the delivery so it shows in the delivery history.
public sealed class NotificationEmailSender
{
    public const int MaxAttempts = 5;

    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(20);

    private readonly IEmailService _emailService;

    public NotificationEmailSender(IEmailService emailService)
    {
        _emailService = emailService;
    }

    // The delivery must be tracked by the given context.
    public async Task AttemptAsync(
        ApplicationDbContext context,
        NotificationDelivery delivery)
    {
        delivery.Attempts++;
        delivery.LastAttemptAtUtc = DateTime.UtcNow;

        if (string.IsNullOrWhiteSpace(delivery.RecipientEmail))
        {
            // EmailService silently ignores an empty address, so check
            // here to avoid recording a false success.
            delivery.Status = DeliveryStatus.Failed;
            delivery.LastError = "The recipient has no email address.";

            await context.SaveChangesAsync();
            return;
        }

        using var timeout = new CancellationTokenSource(SendTimeout);

        try
        {
            await _emailService.SendAsync(
                delivery.RecipientEmail,
                delivery.Title,
                BuildHtml(delivery),
                timeout.Token);

            delivery.Status = DeliveryStatus.Sent;
            delivery.SentAtUtc = DateTime.UtcNow;
            delivery.LastError = null;
        }
        catch (OperationCanceledException)
        {
            delivery.Status = DeliveryStatus.Failed;
            delivery.LastError = "The email server did not respond in time.";
        }
        catch (Exception exception)
        {
            delivery.Status = DeliveryStatus.Failed;
            delivery.LastError = Truncate(
                $"{exception.GetType().Name}: {exception.Message}",
                500);
        }

        await context.SaveChangesAsync();
    }

    private static string BuildHtml(NotificationDelivery delivery)
    {
        // The content is user-controlled text: always encode it.
        var title = WebUtility.HtmlEncode(delivery.Title);
        var message = WebUtility.HtmlEncode(delivery.Message);

        return $"<h2>{title}</h2><p>{message}</p>";
    }

    private static string Truncate(string text, int maxLength)
    {
        return text.Length <= maxLength
            ? text
            : text[..maxLength];
    }
}