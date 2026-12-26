using System.Text.RegularExpressions;

namespace ClassBridge.Client.Contracts;

// The words of a model answer, which the editor offers for its include words:
// each can be dragged (or tapped) into the includes, and an include can be
// stretched over several of them into a phrase.
public static partial class AnswerWords
{
    // A word and where it is in the answer. Words of one line, or of one
    // accepted answer between | signs, can be joined into a phrase.
    public readonly record struct Word(string Text, int Line, int Start, int End);

    // Punctuation around a word is not part of it. A leading minus is ("-3").
    private const string Before = "([{\"'“‘«*";
    private const string After = ".,;:!?…)]}\"'”’»،؛؟*";

    [GeneratedRegex(@"\S+")]
    private static partial Regex Token();

    // A list number or bullet in front of a line, as the marking reads it.
    [GeneratedRegex(@"^\s*(?:\(?[0-9٠-٩]{1,2}\s*[-.)/:،]|\(?[0-9٠-٩]{1,2}\)|\p{L}\)|[-•*–·])\s+")]
    private static partial Regex ListMark();

    public static List<Word> Of(string? answer)
    {
        var words = new List<Word>();
        var line = 0;
        var start = 0;

        foreach (var part in (answer ?? string.Empty).Split('\n', '|'))
        {
            foreach (Match match in Token().Matches(part, ListMark().Match(part).Length))
            {
                var from = match.Index;
                var to = from + match.Length;

                while (from < to && Before.Contains(part[from])) from++;
                while (to > from && After.Contains(part[to - 1])) to--;

                // A dash or a sign on its own is not offered.
                if (part[from..to].Any(char.IsLetterOrDigit))
                {
                    words.Add(new Word(part[from..to], line, start + from, start + to));
                }
            }

            line++;
            start += part.Length + 1;
        }

        return words;
    }

    // Which of the words some include already has.
    public static HashSet<int> Used(IReadOnlyList<Word> words, IEnumerable<string> terms) =>
        terms.SelectMany(term => Places(words, term))
            .SelectMany(place => Enumerable.Range(place.First, place.Last - place.First + 1))
            .ToHashSet();

    // The include stretched to take in one more word of its line: the answer
    // from the first of them to the last. Null when they cannot be joined: the
    // term is not in the answer, or the word is on another line.
    public static string? Stretch(string answer, IReadOnlyList<Word> words, string term, int target)
    {
        var places = Places(words, term)
            .Where(place => words[place.First].Line == words[target].Line)
            .ToList();

        if (places.Count == 0)
        {
            return null;
        }

        var (first, last) = places.MinBy(place => Math.Max(0, Math.Max(place.First - target, target - place.Last)));
        var phrase = answer[words[Math.Min(first, target)].Start..words[Math.Max(last, target)].End];

        return string.Join(' ', phrase.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    // A term in quotes must be spelled exactly (the same rule as the marking).
    public static (string Text, bool Exact) Unquote(string term) =>
        term.Length > 2 && term[0] is '"' or '“' or '«' && term[^1] is '"' or '”' or '»'
            ? (term[1..^1].Trim(), true)
            : (term, false);

    public static string Quote(string text, bool exact) => exact ? $"\"{text}\"" : text;

    // Where a term stands in the answer, as its first and last word.
    private static List<(int First, int Last)> Places(IReadOnlyList<Word> words, string term)
    {
        var wanted = Of(Unquote(term).Text);
        var places = new List<(int First, int Last)>();

        for (var first = 0; wanted.Count > 0 && first + wanted.Count <= words.Count; first++)
        {
            var last = first + wanted.Count - 1;

            if (words[first].Line == words[last].Line &&
                wanted.Select((word, i) => word.Text.Equals(words[first + i].Text, StringComparison.OrdinalIgnoreCase))
                    .All(same => same))
            {
                places.Add((first, last));
            }
        }

        return places;
    }
}
