using System.Text.Encodings.Web;

namespace ClassBridge.Services;

public static class EmailTemplates
{
    public static string TestMessage(string? fullName)
    {
        string name = HtmlEncoder.Default.Encode(string.IsNullOrWhiteSpace(fullName) ? "Teacher" : fullName);
        return $"""
            <!doctype html>
            <html lang="en"><body style="margin:0;background:#f6f8fc;font-family:Arial,sans-serif;color:#172a46">
                <div style="max-width:560px;margin:32px auto;background:#fff;padding:28px;border-radius:12px">
                    <h1 style="font-size:24px">ClassBridge</h1>
                    <h2 style="font-size:20px">Email connection test</h2>
                    <p>Hello {name},</p>
                    <p>This is the test email you requested from your ClassBridge account.</p>
                    <p>If you can read this message, your outgoing email connection is working.</p>
                    <hr style="border:0;border-top:1px solid #e5eaf1" />
                    <p style="font-size:12px;color:#607086">ClassBridge · Teaching and learning, connected.</p>
                </div>
            </body></html>
            """;
    }

    public static string PasswordReset(string? fullName, string resetLink)
    {
        string name = HtmlEncoder.Default.Encode(string.IsNullOrWhiteSpace(fullName) ? "there" : fullName);
        string link = HtmlEncoder.Default.Encode(resetLink);
        return $"""
            <!doctype html>
            <html lang="en"><body style="margin:0;background:#f6f8fc;font-family:Arial,sans-serif;color:#172a46">
                <div style="max-width:560px;margin:32px auto;background:#fff;padding:28px;border-radius:12px">
                    <h1 style="font-size:24px">ClassBridge</h1>
                    <h2 style="font-size:20px">Reset your password</h2>
                    <p>Hello {name},</p>
                    <p>We received a request to reset the password for your ClassBridge account.</p>
                    <p style="margin:24px 0">
                        <a href="{link}" style="background:#2457c5;color:#fff;padding:12px 20px;border-radius:8px;text-decoration:none;display:inline-block">Choose a new password</a>
                    </p>
                    <p>This link works once and expires in 1 hour.</p>
                    <p>If the button does not work, copy this address into your browser:<br>
                       <span style="word-break:break-all;font-size:13px;color:#2457c5">{link}</span></p>
                    <p>If you did not ask for this, you can ignore this email. Your password stays the same.</p>
                    <hr style="border:0;border-top:1px solid #e5eaf1" />
                    <p style="font-size:12px;color:#607086">ClassBridge · Teaching and learning, connected.</p>
                </div>
            </body></html>
            """;
    }

    public static string ParentInvitation(string? fullName, string? invitedBy, string link)
    {
        string name = HtmlEncoder.Default.Encode(string.IsNullOrWhiteSpace(fullName) ? "there" : fullName);
        string teacher = HtmlEncoder.Default.Encode(string.IsNullOrWhiteSpace(invitedBy) ? "Your child's teacher" : invitedBy);
        string href = HtmlEncoder.Default.Encode(link);
        return $"""
            <!doctype html>
            <html lang="en"><body style="margin:0;background:#f6f8fc;font-family:Arial,sans-serif;color:#172a46">
                <div style="max-width:560px;margin:32px auto;background:#fff;padding:28px;border-radius:12px">
                    <h1 style="font-size:24px">ClassBridge</h1>
                    <h2 style="font-size:20px">Your parent account is ready</h2>
                    <p>Hello {name},</p>
                    <p>{teacher} created a ClassBridge parent account for you, so you can follow your child's classes, homework and results.</p>
                    <p style="margin:24px 0">
                        <a href="{href}" style="background:#2457c5;color:#fff;padding:12px 20px;border-radius:8px;text-decoration:none;display:inline-block">Choose your password</a>
                    </p>
                    <p>This link works once and expires in 1 hour. If it expires, use “Forgot password?” on the sign-in page with this email address.</p>
                    <p>If the button does not work, copy this address into your browser:<br>
                       <span style="word-break:break-all;font-size:13px;color:#2457c5">{href}</span></p>
                    <hr style="border:0;border-top:1px solid #e5eaf1" />
                    <p style="font-size:12px;color:#607086">ClassBridge · Teaching and learning, connected.</p>
                </div>
            </body></html>
            """;
    }

    public static string TestText(string? fullName) =>
        $"Hello {(string.IsNullOrWhiteSpace(fullName) ? "Teacher" : fullName)},\n\n" +
        "This is the test email you requested from your ClassBridge account.\n" +
        "If you can read this message, your outgoing email connection is working.\n\nClassBridge";
}
