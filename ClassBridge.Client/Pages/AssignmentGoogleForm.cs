namespace ClassBridge.Client.Pages;

// Keep the responder URL readable in clients that only render plain instructions.
internal static class AssignmentGoogleForm
{
    private const string Prefix = "Google Form: ";

    public static bool IsValid(string value) =>
        System.Text.RegularExpressions.Regex.IsMatch(value,
            @"\Ahttps://(?:docs\.google\.com/forms/(?:u/[0-9]+/)?d/(?:e/)?[A-Za-z0-9_-]+/viewform|forms\.gle/[A-Za-z0-9_-]+)/?(?:\?[^\s#]*)?(?:#[^\s]*)?\z")
        && Uri.TryCreate(value, UriKind.Absolute, out _);

    public static (string Text, string Url) Split(string? instructions)
    {
        var text = instructions ?? string.Empty;
        int start = text.LastIndexOf('\n') + 1;
        var line = text[start..].Trim();
        if (line.StartsWith(Prefix, StringComparison.Ordinal))
        {
            var url = line[Prefix.Length..].Trim();
            if (IsValid(url)) return (text[..start].TrimEnd(), url);
        }
        return (text, string.Empty);
    }

    public static string Join(string? text, string url) =>
        string.IsNullOrEmpty(url) ? text ?? string.Empty :
        string.IsNullOrWhiteSpace(text) ? Prefix + url : text.TrimEnd() + "\n\n" + Prefix + url;
}
