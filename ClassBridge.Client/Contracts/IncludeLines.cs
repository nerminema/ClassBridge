namespace ClassBridge.Client.Contracts;

// The "include:" lines of an answer. The editor shows each one as its own
// field; they are saved as lines of the model answer, which is what the
// automatic marking reads.
public static class IncludeLines
{
    public const string Prefix = "include:";

    // The word or sentence of an "include:" line, or null for other lines.
    public static string? TermOf(string? line)
    {
        var trimmed = line?.Trim();

        return trimmed is not null &&
               trimmed.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)
            ? trimmed[Prefix.Length..].Trim().Trim('*').Trim()
            : null;
    }

    // A model answer as the text the teacher reads and its include terms.
    public static (string Text, List<string> Terms) Split(string? modelAnswer)
    {
        var text = new List<string>();
        var terms = new List<string>();

        foreach (var line in (modelAnswer ?? string.Empty).Replace("\r", "").Split('\n'))
        {
            var term = TermOf(line);

            if (term is null)
            {
                text.Add(line);
            }
            else if (term.Length > 0)
            {
                terms.Add(term);
            }
        }

        return (string.Join('\n', text).Trim(), terms);
    }

    // The opposite of Split. Empty fields are dropped.
    public static string? Join(string? text, IEnumerable<string> terms)
    {
        var lines = terms
            .Select(Line)
            .Where(line => line.Length > 0)
            .Distinct();

        var result = string.Join('\n', new[] { text?.Trim() ?? string.Empty }
            .Concat(lines)
            .Where(part => part.Length > 0));

        return result.Length == 0 ? null : result;
    }

    // "include: term", or empty when there is no term. Typing the word
    // "include:" in a field does not double it.
    public static string Line(string? term)
    {
        var clean = (TermOf(term) ?? term ?? string.Empty)
            .Replace('\r', ' ')
            .Replace('\n', ' ')
            .Trim();

        return clean.Length == 0 ? string.Empty : $"{Prefix} {clean}";
    }
}
