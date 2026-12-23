namespace ClassBridge.Client.Services;

// The attendance pages' search box: part of the name or of the student code.
public static class StudentSearch
{
    public static bool Matches(string name, string? code, string? search)
    {
        var text = search?.Trim();

        if (string.IsNullOrEmpty(text))
        {
            return true;
        }

        // Codes use 0-9; an Arabic keyboard may type ٠-٩.
        text = string.Concat(text.Select(c =>
            c is >= '٠' and <= '٩' ? (char)('0' + (c - '٠')) : c));

        return name.Contains(text, StringComparison.OrdinalIgnoreCase) ||
            code?.Contains(text, StringComparison.OrdinalIgnoreCase) == true;
    }
}
