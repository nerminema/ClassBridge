namespace ClassBridge.Services.Ebooks;

// The printed text near an answer space, in reading order, for the AI to read.
public static class EbookQuestionText
{
    private const int MaxContext = 450;

    // The text from `boundaryTop` (the answer space above, or the top of the
    // page) down to this answer space. A long text keeps its end, which is
    // the question nearest the space.
    public static string Above(
        IReadOnlyList<PageWord> words,
        double fieldTop,
        double boundaryTop,
        bool backwardsArabic)
    {
        var lines = words
            .Where(word => word.MidY <= fieldTop + 0.004 && word.MidY >= boundaryTop)
            .GroupBy(word => Math.Round(word.MidY / 0.008))
            .OrderBy(group => group.Key)
            .Select(group =>
            {
                var items = group.ToList();
                var arabic = items.Count(word => word.Text.Any(IsArabic)) * 2 > items.Count;

                // Arabic lines read from the right.
                var ordered = arabic
                    ? items.OrderByDescending(word => word.Left)
                    : items.OrderBy(word => word.Left);

                return string.Join(' ', ordered.Select(word => Plain(Reading(word.Text, backwardsArabic))));
            })
            .Where(line => line.Length > 0);

        var text = string.Join('\n', lines);

        return text.Length > MaxContext ? text[^MaxContext..] : text;
    }

    // Some PDFs store Arabic in the order it is drawn, so every word comes out
    // with its letters backwards (ةلمجلا for الجملة). Words that start with
    // "ال" are the most common in Arabic; when more words end with "لا" than
    // start with "ال", the page is backwards.
    public static bool IsArabicBackwards(IReadOnlyList<PageWord> words)
    {
        var forward = words.Count(word => word.Text.Length >= 4 && word.Text.StartsWith("ال", StringComparison.Ordinal));
        var backwards = words.Count(word => word.Text.Length >= 4 && word.Text.EndsWith("لا", StringComparison.Ordinal));

        return backwards > forward;
    }

    private static string Reading(string word, bool backwardsArabic)
    {
        // Numbers and Latin text inside an Arabic word stay as they are.
        if (!backwardsArabic || !word.All(ch => IsArabic(ch) || ch is '(' or ')' or '؟' or ':' or '،'))
        {
            return word;
        }

        var letters = word.ToCharArray();
        Array.Reverse(letters);

        return new string(letters);
    }

    // The same word with the letters some PDF fonts use for ي ه ك.
    private static string Plain(string word) =>
        word.Replace('ی', 'ي').Replace('ھ', 'ه').Replace('ک', 'ك');

    private static bool IsArabic(char ch) => ch is >= '؀' and <= 'ۿ';
}
