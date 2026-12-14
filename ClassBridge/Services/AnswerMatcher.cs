using System.Text;
using System.Text.RegularExpressions;

namespace ClassBridge.Services;

// Decides whether a typed answer has what an "include:" line asks for.
//
//   include: osmosis
//       a word or two: the answer must contain exactly that.
//   include: Plants make their food using sunlight
//       a sentence: the answer must be close to it, with most of its
//       important words in any order.
internal static partial class AnswerMatcher
{
    public const string Prefix = "include:";

    // A phrase this short has to appear in the answer as it is written.
    private const int SentenceWords = 3;

    // The part of the important words an answer needs to be "close".
    private const double EnoughWords = 0.7;

    private static readonly HashSet<string> CommonWords = new[]
    {
        "a", "an", "the", "is", "are", "was", "were", "be", "been", "being", "am",
        "it", "its", "this", "that", "these", "those", "they", "them", "their",
        "he", "she", "his", "her", "we", "our", "you", "your", "i",
        "of", "in", "on", "at", "to", "for", "from", "by", "with", "as", "into",
        "and", "or", "but", "so", "then", "than", "because", "when", "where",
        "which", "who", "what", "how", "why", "there", "do", "does", "did",
        "has", "have", "had", "can", "will", "would", "also", "very",
        "من", "في", "على", "الى", "عن", "مع", "هو", "هي", "هم", "هذا", "هذه",
        "ذلك", "تلك", "التي", "الذي", "الذين", "ثم", "او", "ان", "كان", "كانت",
        "ما", "كل", "بعد", "قبل", "عند", "و", "ف", "ب", "ل", "اي", "قد", "حيث"
    }.Select(Root).ToHashSet();

    private static readonly HashSet<string> Negations =
    [
        "not", "no", "never", "none", "cannot", "without", "neither", "nor",
        "لا", "ليس", "ليست", "لم", "لن", "غير", "بدون", "عدم"
    ];

    [GeneratedRegex(@"\d+(?:[.,]\d+)*|[\p{L}\p{M}]+(?:['’][\p{L}]+)?")]
    private static partial Regex Word();

    // The word or sentence of an "include:" line, or null for other lines.
    // "include: *word*" and "include: word" both mean the word.
    public static string? TermOf(string? line)
    {
        var trimmed = line?.Trim();

        if (trimmed is null ||
            !trimmed.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var term = trimmed[Prefix.Length..].Trim().Trim('*').Trim();

        return term.Length == 0 ? null : term;
    }

    public static List<string> TermsOf(string? modelAnswer) =>
        (modelAnswer ?? string.Empty)
            .Split('\n')
            .Select(TermOf)
            .OfType<string>()
            .ToList();

    // Adds "include:" lines to a model answer, so that any answer close to
    // it is marked automatically. Lines the teacher wrote are kept.
    public static string? WithInclude(string? modelAnswer, int maxLength)
    {
        var text = modelAnswer?.Trim();

        if (string.IsNullOrEmpty(text) || TermsOf(text).Count > 0)
        {
            return text;
        }

        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries |
                                     StringSplitOptions.TrimEntries);

        var result = text + "\n" + string.Join(
            "\n",
            lines.Select(line => $"{Prefix} {line}"));

        // Too long to mark by comparing words: it stays for the teacher.
        return result.Length <= maxLength ? result : text;
    }

    // The same for one accepted answer of a fill in the blank question.
    // Numbers and very short words stay exact, because "5" is also inside
    // "15" and "no" is also inside "know".
    public static string AsInclude(string answer, int maxLength)
    {
        var text = answer.Trim();

        return text.Length < 4 || !text.Any(char.IsLetter) ||
               TermOf(text) is not null ||
               text.Length + Prefix.Length + 1 > maxLength
            ? text
            : $"{Prefix} {text}";
    }

    public static bool Matches(string? answer, string term, string? question)
    {
        var wanted = Words(term);

        if (Simplify(answer).Contains(Simplify(term), StringComparison.Ordinal))
        {
            // "5" is also inside "15" and "no" is also inside "know", so
            // numbers and very short words must stand on their own.
            if (term.Trim().Length >= 4 && term.Any(char.IsLetter))
            {
                return true;
            }

            var whole = Words(answer).Select(Root).ToHashSet();

            return wanted.All(word => whole.Contains(Root(word)));
        }

        // Formulas and comparisons change meaning with a single sign.
        if (wanted.Count < SentenceWords ||
            term.IndexOfAny(['<', '>', '=', '^', '≤', '≥', '≠']) >= 0)
        {
            return false;
        }

        var given = Words(answer);

        // "It dissolves" must not pass for "It does not dissolve".
        if (wanted.Any(IsNegation) != given.Any(IsNegation))
        {
            return false;
        }

        var have = given.Select(Root).ToHashSet();

        // Every number in the model answer has to be right.
        if (wanted.Any(word => char.IsDigit(word[0]) && !have.Contains(word)))
        {
            return false;
        }

        var important = wanted
            .Where(word => !IsNegation(word))
            .Select(Root)
            .Where(root => !CommonWords.Contains(root))
            .Distinct()
            .ToList();

        // Words taken from the question prove nothing.
        var asked = Words(question).Select(Root).ToHashSet();
        var telling = important.Where(root => !asked.Contains(root)).ToList();

        if (telling.Count > 0)
        {
            important = telling;
        }

        return important.Count > 0 &&
               important.Count(have.Contains) >=
               Math.Ceiling(important.Count * EnoughWords);
    }

    private static bool IsNegation(string word) =>
        Negations.Contains(word) || word.EndsWith("n't", StringComparison.Ordinal);

    private static List<string> Words(string? text) =>
        Word().Matches(Letters(text))
            .Select(match => match.Value)
            .ToList();

    // Lower case, without Arabic vowel marks, and with the letters people
    // swap when typing (أ إ آ ا / ة ه / ى ي) written one way.
    private static string Letters(string? text)
    {
        var builder = new StringBuilder();

        foreach (var letter in (text ?? string.Empty).ToLowerInvariant())
        {
            if (letter is (>= 'ً' and <= 'ْ') or 'ٰ' or 'ـ')
            {
                continue;
            }

            builder.Append(letter switch
            {
                'أ' or 'إ' or 'آ' or 'ٱ' => 'ا',
                'ة' => 'ه',
                'ى' => 'ي',
                '’' => '\'',
                >= '٠' and <= '٩' => (char)('0' + letter - '٠'),
                _ => letter
            });
        }

        return builder.ToString();
    }

    private static string Simplify(string? text) =>
        string.Join(' ', Letters(text)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    // "evaporates", "evaporated" and "evaporation" count as one word, and
    // so do "الماء" and "والماء".
    private static string Root(string word)
    {
        if (char.IsDigit(word[0]))
        {
            return word;
        }

        if (word[0] >= '؀')
        {
            foreach (var start in new[] { "وال", "بال", "كال", "فال", "ال", "لل" })
            {
                if (word.StartsWith(start, StringComparison.Ordinal) &&
                    word.Length - start.Length >= 3)
                {
                    return word[start.Length..];
                }
            }

            return word;
        }

        if (word.EndsWith("'s", StringComparison.Ordinal))
        {
            word = word[..^2];
        }

        foreach (var end in new[] { "ions", "ion", "ing", "ies", "ed", "es", "s", "e", "y" })
        {
            if (word.EndsWith(end, StringComparison.Ordinal) &&
                word.Length - end.Length >= 4)
            {
                return word[..^end.Length];
            }
        }

        // Short plurals: "cats", "rays".
        return word.Length == 4 && word[3] == 's' && word[2] != 's'
            ? word[..3]
            : word;
    }
}
