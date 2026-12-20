using System.Text;
using System.Text.RegularExpressions;

namespace ClassBridge.Services.Ai;

// A fixed check that runs on a student's message before the model sees it, so
// the rules do not depend on the model behaving. English and Arabic.
public static partial class ConductFilter
{
    public const string Sexual = "inappropriate content";
    public const string Abusive = "abusive language";

    // A trailing * matches any word starting with the term; the rest must match whole.
    private static readonly string[] SexualTerms =
    [
        "sex", "sexy", "sexual*", "porn*", "nsfw", "nude*", "naked", "horny", "boob*", "penis", "vagina",
        "orgasm*", "masturbat*", "erotic*", "blowjob*", "handjob*", "cum", "dick", "dicks", "pussy", "anal", "hentai",
        "سكس", "نيك*", "زب", "طيز", "كس", "بورن*", "اباحي*", "ممحون*", "استمناء", "ايروتيك*", "عاري", "عاريه", "متناك*"
    ];

    private static readonly string[] AbusiveTerms =
    [
        "fuck*", "shit*", "bitch*", "bastard*", "asshole*", "ass", "cunt*", "slut*", "whore*", "dumbass", "retard*",
        "nigg*", "motherfuck*",
        "شرموط*", "عاهر*", "قحب*", "منيوك*", "خول", "معرص*", "ابن الكلب", "ابن الشرموطه"
    ];

    private static readonly HashSet<string> SexualExact = Exact(SexualTerms);
    private static readonly string[] SexualStems = Stems(SexualTerms);
    private static readonly HashSet<string> AbusiveExact = Exact(AbusiveTerms);
    private static readonly string[] AbusiveStems = Stems(AbusiveTerms);
    private static readonly string[] AbusivePhrases = AbusiveTerms.Where(t => t.Contains(' ')).Select(Normalise).ToArray();

    // Returns the kind of problem, or null when the message is fine.
    public static string? Check(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return null;

        var text = Normalise(message);
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        if (words.Any(w => SexualExact.Contains(w) || SexualStems.Any(w.StartsWith))) return Sexual;

        if (words.Any(w => AbusiveExact.Contains(w) || AbusiveStems.Any(w.StartsWith)) ||
            AbusivePhrases.Any(text.Contains))
        {
            return Abusive;
        }

        return null;
    }

    // "Solve my homework", "give me the quiz answers": answered with a fixed refusal.
    public static bool AsksForSolution(string? message) =>
        !string.IsNullOrWhiteSpace(message) && SolutionRequest().IsMatch(message);

    [GeneratedRegex(
        @"\b(solve|cheat\s+on|(do|finish|complete|write)\s+(my|the)|answer\s+(my|the|this|these|question)|(give|tell|show|send)\s+me\s+the\s+(answers?|solutions?))\b.{0,40}\b(homework|home\s*work|quiz|exam|test|assignment|exercises?|worksheet|questions?|problems?)|\b(homework|quiz|exam|assignment|exercise|worksheet|question\s*\d*)\b.{0,30}\b(answers?|solutions?)\b|(?<!\p{L})(حل|حلي|جاوب|جاوبلي|اجابه|إجابة|اجابة|اعمل|اعملي|خلص|خلصلي)(?!\p{L}).{0,40}(الواجب|واجب|كويز|اختبار|امتحان|تمرين|تمارين|سؤال|اسئله|أسئلة|الاسئله)|(الواجب|واجب|كويز|اختبار|امتحان|تمرين|سؤال)(?!\p{L}).{0,30}(?<!\p{L})(حل|اجابه|إجابة|اجابة|الحل)(?!\p{L})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SolutionRequest();

    private static HashSet<string> Exact(IEnumerable<string> terms) =>
        terms.Where(t => !t.EndsWith('*') && !t.Contains(' ')).Select(Normalise).ToHashSet();

    private static string[] Stems(IEnumerable<string> terms) =>
        terms.Where(t => t.EndsWith('*')).Select(t => Normalise(t.TrimEnd('*'))).ToArray();

    // Lower case, no Arabic marks, one spelling per Arabic letter, common
    // look-alike symbols turned back to letters, a letter repeated three or
    // more times cut to one ("fuuuck" reads as "fuck"), everything else a space.
    public static string Normalise(string text)
    {
        var builder = new StringBuilder(text.Length);

        foreach (var raw in text.Normalize(NormalizationForm.FormKD))
        {
            if (raw == '\u0640' || (raw >= '\u064B' && raw <= '\u065F')) continue;

            var c = char.ToLowerInvariant(raw) switch
            {
                '0' => 'o',
                '1' => 'i',
                '3' => 'e',
                '4' => 'a',
                '5' => 's',
                '@' => 'a',
                '$' => 's',
                'أ' or 'إ' or 'آ' => 'ا',
                'ى' => 'ي',
                'ة' => 'ه',
                var other => other
            };

            if (char.IsLetter(c)) builder.Append(c);
            else if (builder.Length > 0 && builder[^1] != ' ') builder.Append(' ');
        }

        return Repeats().Replace(builder.ToString().Trim(), "$1");
    }

    [GeneratedRegex(@"(\p{L})\1{2,}")]
    private static partial Regex Repeats();
}
