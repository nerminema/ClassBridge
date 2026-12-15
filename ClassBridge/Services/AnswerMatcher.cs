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

    // A list number or bullet in front of a line: "1- ", "2) ", "أ) ", "- ".
    // "1.5 litres" is a number, not a list mark.
    [GeneratedRegex(@"^(?:\(?[0-9٠-٩]{1,2}\s*[-.)/:،]|\(?[0-9٠-٩]{1,2}\)|\p{L}\)|[-•*–·])\s+")]
    private static partial Regex ListMark();

    // "x = 3", "س = 3", "y = -2.5": a variable and its value.
    [GeneratedRegex(@"^(\p{L}{1,3})=(-?\d+(?:[.,/]\d+)?)$")]
    private static partial Regex Equation();

    // A number standing on its own, with its minus sign ("س - 3" has no
    // minus 3 in it, "x = -3" does).
    [GeneratedRegex(@"(?<![\p{L}\d])-?\d+(?:[.,/]\d+)*")]
    private static partial Regex Number();

    [GeneratedRegex(@"\s*([=<>+\-×÷*/^≤≥≠])\s*")]
    private static partial Regex SpacedSign();

    public static string WithoutListMark(string line) =>
        ListMark().Replace(line.Trim(), string.Empty).Trim();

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

        var term = WithoutListMark(trimmed[Prefix.Length..].Trim().Trim('*').Trim());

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
            lines.Select(WithoutListMark)
                .Where(line => line.Length > 0)
                .Select(line => $"{Prefix} {line}"));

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
        // "include: "alkane"" in quotes must be spelled exactly, for words
        // where one letter changes the meaning.
        var exact = term.Length > 2 && term[0] is '"' or '“' or '«' &&
                    term[^1] is '"' or '”' or '»';

        if (exact)
        {
            term = term[1..^1].Trim();
        }

        var wanted = Words(term);

        if (wanted.Count == 0)
        {
            return false;
        }

        // "x = 3": the answer "3" is right too, and so is working that
        // ends with it ("x - 3 = 0, so x = 3"). The last number decides,
        // so "x = 35" is wrong.
        if (Equation().Match(Simplify(term)) is { Success: true } equation)
        {
            var value = equation.Groups[2].Value.Replace(',', '.');
            var last = Number().Matches(Letters(answer)).LastOrDefault()?.Value.Replace(',', '.');

            return last == value;
        }

        if (Simplify(answer).Contains(Simplify(term), StringComparison.Ordinal))
        {
            // "5" is also inside "15" and "no" is also inside "know", so
            // numbers and very short words must stand on their own.
            if (term.Trim().Length >= 4 && term.Any(char.IsLetter))
            {
                return true;
            }

            var whole = Words(answer).Select(Root).ToHashSet();

            if (wanted.All(word => whole.Contains(Root(word))))
            {
                return true;
            }
        }

        // Formulas and comparisons change meaning with a single sign.
        if (exact || term.IndexOfAny(['<', '>', '=', '^', '≤', '≥', '≠']) >= 0)
        {
            return false;
        }

        var given = Words(answer);

        // A word or two: the same words in the same order, each allowed a
        // small spelling mistake ("osmosys" for "osmosis").
        if (wanted.Count < SentenceWords)
        {
            for (var start = 0; start + wanted.Count <= given.Count; start++)
            {
                if (wanted.Select((word, i) => Alike(word, given[start + i])).All(ok => ok))
                {
                    return true;
                }
            }

            return false;
        }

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

        // Each important word may be misspelled a little.
        return important.Count > 0 &&
               important.Count(root => have.Contains(root) ||
                                       given.Any(word => Similar(root, Root(word)) || Similar(root, word))) >=
               Math.Ceiling(important.Count * EnoughWords);
    }

    // Two typed words: a typo can change how a word is shortened to its
    // root ("procces" loses "es", "process" only "s"), so both forms count.
    private static bool Alike(string wanted, string given) =>
        Similar(Root(wanted), Root(given)) || Similar(wanted, given);

    // The same word, or the same word with a typing mistake: one wrong,
    // missing, extra or swapped letter, or two in a word of 8 letters or
    // more. Numbers and words under 4 letters must be exact, and so must
    // the first letter, so that "cell" does not pass for "bell".
    private static bool Similar(string wanted, string given)
    {
        if (wanted == given)
        {
            return true;
        }

        // Arabic verbs change their first letter with the person:
        // "يتبخر", "تتبخر", "نتبخر", "أتبخر" are one verb, and "تمطر" has
        // "مطر" in it. Both words are also tried without that letter.
        if (wanted[0] >= '؀' && given[0] >= '؀')
        {
            foreach (var a in WithoutVerbLetter(wanted))
            {
                foreach (var b in WithoutVerbLetter(given))
                {
                    if ((a != wanted || b != given) && Similar(a, b))
                    {
                        return true;
                    }
                }
            }
        }

        if (wanted.Length < 4 || given.Length < 4 ||
            char.IsDigit(wanted[0]) || char.IsDigit(given[0]) ||
            wanted[0] != given[0])
        {
            return false;
        }

        var allowed = wanted.Length >= 8 ? 2 : 1;

        return Math.Abs(wanted.Length - given.Length) <= allowed &&
               Distance(wanted, given) <= allowed;
    }

    // The word, and the word without a first ي ت ن ا when 3 letters are
    // left (أ is already ا).
    private static IEnumerable<string> WithoutVerbLetter(string word)
    {
        yield return word;

        if (word.Length >= 4 && word[0] is 'ي' or 'ت' or 'ن' or 'ا')
        {
            yield return word[1..];
        }
    }

    // Letters to change, add, remove or swap with the next one to turn one
    // word into the other.
    private static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];

        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;

        for (var i = 1; i <= a.Length; i++)
        {
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;

                d[i, j] = Math.Min(
                    Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1),
                    d[i - 1, j - 1] + cost);

                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                {
                    d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
                }
            }
        }

        return d[a.Length, b.Length];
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

    // One space between words and none around signs, so "x=3" is "x = 3".
    private static string Simplify(string? text) =>
        SpacedSign().Replace(string.Join(' ', Letters(text)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), "$1");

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
            foreach (var start in new[] { "وال", "بال", "كال", "فال", "ال", "لل", "و" })
            {
                if (word.StartsWith(start, StringComparison.Ordinal) &&
                    word.Length - start.Length >= 3)
                {
                    word = word[start.Length..];
                    break;
                }
            }

            // "صلبة" and "صلب", "غازية" and "غاز", "سائلة" and "سائل",
            // "الطاقات" and "الطاقة" count as one word (ة is already ه).
            foreach (var end in new[] { "يه", "ات", "ون", "ين", "ه" })
            {
                if (word.EndsWith(end, StringComparison.Ordinal) &&
                    word.Length - end.Length >= 3)
                {
                    return word[..^end.Length];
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
