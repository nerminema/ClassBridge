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

    public static string TestText(string? fullName) =>
        $"Hello {(string.IsNullOrWhiteSpace(fullName) ? "Teacher" : fullName)},\n\n" +
        "This is the test email you requested from your ClassBridge account.\n" +
        "If you can read this message, your outgoing email connection is working.\n\nClassBridge";
}
