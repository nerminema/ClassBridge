using System.Text.RegularExpressions;
using ClassBridge.Models;

namespace ClassBridge.Services.Ebooks;

// One word of a page, with its box as fractions (0 to 1) of the page,
// measured from the top left.
public readonly record struct PageWord(
    string Text,
    double Left,
    double Top,
    double Right,
    double Bottom)
{
    public double Height => Bottom - Top;

    public double MidY => (Top + Bottom) / 2;
}

// A thin horizontal mark drawn on the page (a line, an underscore line, or
// one dot of a dotted line), as fractions of the page from the top left.
public readonly record struct PageRule(double Left, double Right, double Y);

// A thin vertical mark: used to recognise table borders.
public readonly record struct PageBar(double X, double Top, double Bottom);

public readonly record struct DetectedField(
    EbookFieldKind Kind,
    double X,
    double Y,
    double Width,
    double Height,
    string? Label,
    string? GroupKey);

// Finds the places on a page where a student is expected to write: the dots
// or underscores of a "complete the sentence" line, empty brackets, the blank
// space under a written question, and the a) b) c) options of a multiple
// choice question. Rules only (no AI), tuned to be conservative: a missed
// space is added by the teacher in the editor; a wrong one is deleted.
public static partial class EbookFieldDetector
{
    [GeneratedRegex(@"[.\u2026_\u2024\u00B7\u2022\u2500]{3,}|(?:\s?[-\u2013\u2014]){6,}")]
    private static partial Regex FillRun();

    // A question: starts with a number (Latin, Arabic-Indic or Eastern) or
    // "Q"/"س" and ends with a question mark or colon.
    [GeneratedRegex(@"^\s*(?:(?:q|question|س|سؤال)\s*)?[\(\[]?[0-9\u0660-\u0669\u06F0-\u06F9]{1,3}[\)\]\.\-:]?", RegexOptions.IgnoreCase)]
    private static partial Regex QuestionStart();

    [GeneratedRegex(@"[?\u061F:]\s*$")]
    private static partial Regex QuestionEnd();

    [GeneratedRegex(@"[0-9\u0660-\u0669\u06F0-\u06F9]{1,3}[\)\]\.\-:]?\s*$")]
    private static partial Regex NumberAtEnd();

    [GeneratedRegex(@"^\s*[?\u061F:]")]
    private static partial Regex QuestionMarkFirst();

    private const string OptionLetters = "abcdABCD\u0623\u0627\u0628\u062C\u062F\u0647";

    public static List<DetectedField> Detect(
        IReadOnlyList<PageWord> words,
        double pageWidthPoints,
        double pageHeightPoints,
        string pageKey) =>
        Detect(words, [], [], pageWidthPoints, pageHeightPoints, pageKey);

    public static List<DetectedField> Detect(
        IReadOnlyList<PageWord> words,
        IReadOnlyList<PageRule> rules,
        IReadOnlyList<PageBar> bars,
        double pageWidthPoints,
        double pageHeightPoints,
        string pageKey)
    {
        var fields = new List<DetectedField>();

        if (words.Count < 5)
        {
            return fields;
        }

        var lines = BuildLines(words);
        var typical = TypicalLineHeight(lines);

        // Drawn lines first: dotted or solid answer lines and underscores.
        fields.AddRange(FromRules(rules, bars, lines, typical, pageWidthPoints, pageHeightPoints));

        var fillOnlyLines = new List<Line>();

        foreach (var line in lines)
        {
            var blanks = BlanksIn(line, typical, pageWidthPoints, pageHeightPoints);

            if (blanks.Count == 1 && line.Words.Count == 1 && blanks[0].Width > 0.3)
            {
                // The whole line is one fill line: candidate for a written answer.
                fillOnlyLines.Add(line);
                continue;
            }

            fields.AddRange(blanks.Where(blank => !Overlaps(blank, fields)));
        }

        fields.AddRange(WrittenFromFillLines(fillOnlyLines, typical)
            .Where(field => !Overlaps(field, fields)));
        fields.AddRange(WrittenUnderQuestions(lines, typical, fields));
        fields.AddRange(Choices(lines, typical, pageWidthPoints, pageHeightPoints, pageKey));

        return fields
            .OrderBy(field => Math.Round(field.Y, 2))
            .ThenBy(field => field.X)
            .ToList();
    }

    private static bool Overlaps(DetectedField field, IEnumerable<DetectedField> others) =>
        others.Any(other =>
        {
            var width = Math.Min(field.X + field.Width, other.X + other.Width) - Math.Max(field.X, other.X);
            var height = Math.Min(field.Y + field.Height, other.Y + other.Height) - Math.Max(field.Y, other.Y);

            return width > 0 && height > 0 &&
                   width * height > 0.3 * Math.Min(field.Width * field.Height, other.Width * other.Height);
        });

    private sealed record Segment(double Left, double Right, double Y, int Pieces)
    {
        public double Width => Right - Left;
    }

    // Answer lines drawn as graphics. Dotted lines come as hundreds of tiny
    // squares; they are joined first. Table borders (a vertical line at an
    // end) and underlines (text sitting on the line) are not answer lines.
    private static List<DetectedField> FromRules(
        IReadOnlyList<PageRule> rules,
        IReadOnlyList<PageBar> bars,
        List<Line> lines,
        double typical,
        double pageWidthPoints,
        double pageHeightPoints)
    {
        var result = new List<DetectedField>();

        if (rules.Count == 0)
        {
            return result;
        }

        var pt = 1 / Math.Max(pageWidthPoints, 1);
        var ptY = 1 / Math.Max(pageHeightPoints, 1);

        // Join pieces on the same height that touch or nearly touch.
        var segments = new List<Segment>();

        foreach (var row in rules
                     .OrderBy(rule => rule.Y)
                     .ThenBy(rule => rule.Left)
                     .GroupBy(rule => Math.Round(rule.Y / (ptY * 1.5))))
        {
            Segment? current = null;

            foreach (var rule in row.OrderBy(rule => rule.Left))
            {
                if (current is not null && rule.Left - current.Right <= 4.5 * pt)
                {
                    current = current with
                    {
                        Right = Math.Max(current.Right, rule.Right),
                        Pieces = current.Pieces + 1
                    };
                }
                else
                {
                    if (current is not null) segments.Add(current);
                    current = new Segment(rule.Left, rule.Right, rule.Y, 1);
                }
            }

            if (current is not null) segments.Add(current);
        }

        var words = lines.SelectMany(line => line.Words).ToList();

        var answerLines = segments
            .Where(segment => segment.Width >= 25 * pt)
            .Where(segment => !IsTableBorder(segment, bars, pt, ptY))
            .Where(segment => !words.Any(word =>
                // Text sitting on the line: an underline or a heading rule.
                Math.Min(word.Right, segment.Right) - Math.Max(word.Left, segment.Left) > 2 * pt &&
                word.Bottom > segment.Y - 7 * ptY &&
                word.Bottom < segment.Y + 2.5 * ptY))
            .OrderBy(segment => segment.Y)
            .ToList();

        // Long lines are for written answers; a solid one alone is usually
        // a separator (above a footer), so it needs a dotted look or company.
        var wide = answerLines.Where(segment => segment.Width >= 0.33).ToList();
        var used = new HashSet<Segment>();

        for (var index = 0; index < wide.Count; index++)
        {
            var first = wide[index];

            if (used.Contains(first))
            {
                continue;
            }

            var stack = new List<Segment> { first };
            used.Add(first);

            for (var next = index + 1; next < wide.Count; next++)
            {
                var candidate = wide[next];

                // Same style only: a solid footer rule is not one more dotted line.
                if (candidate.Pieces >= 8 == first.Pieces >= 8 &&
                    candidate.Y - stack[^1].Y <= 48 * ptY &&
                    Math.Abs(candidate.Left - first.Left) < 20 * pt &&
                    !TextBetween(words, stack[^1].Y, candidate.Y, first.Left, first.Right))
                {
                    stack.Add(candidate);
                    used.Add(candidate);
                }
            }

            var dotted = stack.Any(segment => segment.Pieces >= 8);

            if (!dotted && stack.Count < 2)
            {
                continue;
            }

            var spacing = stack.Count > 1
                ? (stack[^1].Y - stack[0].Y) / (stack.Count - 1)
                : 24 * ptY;

            var top = first.Y - Math.Min(spacing * 0.85, 30 * ptY);

            // Never cover the question above.
            var above = words
                .Where(word => word.Bottom <= first.Y - 2 * ptY &&
                               word.Right > stack.Min(s => s.Left) &&
                               word.Left < stack.Max(s => s.Right))
                .Select(word => word.Bottom)
                .DefaultIfEmpty(0)
                .Max();

            top = Math.Max(top, above + 2 * ptY);

            var left = stack.Min(segment => segment.Left);
            var right = stack.Max(segment => segment.Right);
            var bottom = stack[^1].Y + 2 * ptY;

            if (bottom - top < typical)
            {
                continue;
            }

            result.Add(new DetectedField(
                EbookFieldKind.Written, left, top, right - left, bottom - top, null, null));
        }

        // Short lines are blanks inside a sentence: "the capital is ____".
        foreach (var segment in answerLines.Where(segment => segment.Width < 0.33))
        {
            var height = Math.Max(typical * 1.45, 14 * ptY);

            result.Add(new DetectedField(
                EbookFieldKind.Blank,
                segment.Left,
                Math.Max(segment.Y + 2 * ptY - height, 0),
                segment.Width,
                height,
                null,
                null));
        }

        return result;
    }

    private static bool IsTableBorder(
        Segment segment,
        IReadOnlyList<PageBar> bars,
        double pt,
        double ptY) =>
        bars.Any(bar =>
            (Math.Abs(bar.X - segment.Left) <= 2.5 * pt || Math.Abs(bar.X - segment.Right) <= 2.5 * pt) &&
            bar.Top - 2 * ptY <= segment.Y &&
            bar.Bottom + 2 * ptY >= segment.Y);

    private static bool TextBetween(
        List<PageWord> words,
        double fromY,
        double toY,
        double left,
        double right) =>
        words.Any(word =>
            word.MidY > fromY && word.MidY < toY &&
            word.Right > left && word.Left < right);

    private sealed class Line
    {
        public List<PageWord> Words { get; } = [];

        public double Top => Words.Min(word => word.Top);

        public double Bottom => Words.Max(word => word.Bottom);

        public double Left => Words.Min(word => word.Left);

        public double Right => Words.Max(word => word.Right);

        public double Height => Bottom - Top;

        public string Text => string.Join(" ", Words.OrderBy(word => word.Left).Select(word => word.Text));
    }

    private static List<Line> BuildLines(IReadOnlyList<PageWord> words)
    {
        var lines = new List<Line>();

        foreach (var word in words
                     .Where(word => !string.IsNullOrWhiteSpace(word.Text))
                     .OrderBy(word => word.MidY))
        {
            var line = lines.LastOrDefault();

            if (line is not null &&
                Math.Abs(word.MidY - line.Words.Average(w => w.MidY)) <
                Math.Max(word.Height, line.Height) * 0.5)
            {
                line.Words.Add(word);
            }
            else
            {
                var created = new Line();
                created.Words.Add(word);
                lines.Add(created);
            }
        }

        foreach (var line in lines)
        {
            line.Words.Sort((a, b) => a.Left.CompareTo(b.Left));
        }

        return lines;
    }

    private static double TypicalLineHeight(List<Line> lines)
    {
        var heights = lines
            .Select(line => line.Height)
            .Where(height => height > 0)
            .OrderBy(height => height)
            .ToList();

        return heights.Count == 0 ? 0.02 : heights[heights.Count / 2];
    }

    // Dots, underscores and empty brackets inside a line.
    private static List<DetectedField> BlanksIn(
        Line line,
        double typical,
        double pageWidthPoints,
        double pageHeightPoints)
    {
        var result = new List<DetectedField>();
        var height = Math.Max(line.Height, typical);

        for (var index = 0; index < line.Words.Count; index++)
        {
            var word = line.Words[index];
            var text = word.Text;
            var length = Math.Max(text.Length, 1);

            foreach (Match run in FillRun().Matches(text))
            {
                // A short run of dots is punctuation (an ellipsis in a title).
                if (run.Length < 4 && !text.Contains('_'))
                {
                    continue;
                }

                var left = word.Left + (word.Right - word.Left) * run.Index / length;
                var right = word.Left + (word.Right - word.Left) * (run.Index + run.Length) / length;

                result.Add(Blank(left, right, word, height, pageWidthPoints));
            }

            // "( )", "[ ]", "()" and "[]".
            if (text is "()" or "[]" or "( )" or "[ ]")
            {
                result.Add(Blank(word.Left, word.Right, word, height, pageWidthPoints));
            }
            else if (text is "(" or "[" &&
                     index + 1 < line.Words.Count &&
                     line.Words[index + 1].Text is ")" or "]")
            {
                var closing = line.Words[index + 1];
                result.Add(Blank(word.Left, closing.Right, word, height, pageWidthPoints));
                index++;
            }
        }

        return result;
    }

    private static DetectedField Blank(
        double left,
        double right,
        PageWord word,
        double height,
        double pageWidthPoints)
    {
        // Room to write: about 2.5 cm for dots; brackets keep their own size
        // so they do not cover the words beside them.
        var isBracket = (right - left) * pageWidthPoints < 30 && !word.Text.Contains('.') && !word.Text.Contains('_');
        var minimum = (isBracket ? 22 : 70) / Math.Max(pageWidthPoints, 1);
        var width = Math.Max(right - left, minimum);
        var centre = (left + right) / 2;
        var x = Math.Clamp(centre - width / 2, 0, 1 - width);
        var boxHeight = height * 1.35;

        return new DetectedField(
            EbookFieldKind.Blank,
            x,
            Math.Max(word.MidY - boxHeight / 2, 0),
            width,
            boxHeight,
            null,
            null);
    }

    // Lines that are only a long fill line, one under another, are an answer
    // area: one written box covers the stack.
    private static IEnumerable<DetectedField> WrittenFromFillLines(
        List<Line> lines,
        double typical)
    {
        var index = 0;

        while (index < lines.Count)
        {
            var first = lines[index];
            var last = first;
            var count = 1;

            while (index + count < lines.Count &&
                   lines[index + count].Top - last.Bottom < typical * 2.6 &&
                   Math.Abs(lines[index + count].Left - first.Left) < 0.05)
            {
                last = lines[index + count];
                count++;
            }

            var left = lines.Skip(index).Take(count).Min(line => line.Left);
            var right = lines.Skip(index).Take(count).Max(line => line.Right);
            var top = first.Top - typical * 0.4;
            var bottom = last.Bottom + typical * 0.3;

            yield return new DetectedField(
                EbookFieldKind.Written,
                left,
                Math.Max(top, 0),
                right - left,
                Math.Max(bottom - top, typical * 1.8),
                null,
                null);

            index += count;
        }
    }

    // The empty space under a question that has no dots and no options.
    private static IEnumerable<DetectedField> WrittenUnderQuestions(
        List<Line> lines,
        double typical,
        List<DetectedField> existing)
    {
        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index];
            var text = line.Text;

            // Right-to-left lines can come out reversed: the number at the
            // end and the question mark at the start.
            var numbered = QuestionStart().IsMatch(text) || NumberAtEnd().IsMatch(text);
            var asks = QuestionEnd().IsMatch(text) || QuestionMarkFirst().IsMatch(text);

            if (!numbered || !asks)
            {
                continue;
            }

            var next = index + 1 < lines.Count ? lines[index + 1].Top : 0.94;
            var gapTop = line.Bottom + typical * 0.3;
            var gapBottom = next - typical * 0.3;

            if (gapBottom - gapTop < typical * 3.2)
            {
                continue;
            }

            // Options follow: a multiple choice question, not a written one.
            if (index + 1 < lines.Count &&
                lines[index + 1].Words.Any(word => IsOptionMarker(word.Text, out _)))
            {
                continue;
            }

            gapBottom = Math.Min(gapBottom, gapTop + typical * 7);

            var overlaps = existing.Any(field =>
                field.Y < gapBottom && field.Y + field.Height > gapTop);

            if (overlaps)
            {
                continue;
            }

            var left = Math.Max(line.Left, 0.04);
            var right = Math.Max(line.Right, left + 0.3);

            yield return new DetectedField(
                EbookFieldKind.Written,
                left,
                gapTop,
                Math.Min(right, 0.96) - left,
                gapBottom - gapTop,
                null,
                null);
        }
    }

    private static bool IsOptionMarker(string text, out char letter)
    {
        letter = '\0';

        if (text.Length is < 2 or > 4 ||
            !(text.Contains(')') || text.Contains('(') || text.EndsWith('.') || text.StartsWith('.')))
        {
            return false;
        }

        var core = text.Trim('(', ')', '.', '[', ']', '-', ' ');

        if (core.Length != 1 || OptionLetters.IndexOf(core[0]) < 0)
        {
            return false;
        }

        letter = core[0];
        return true;
    }

    private static int OrderOf(char letter) =>
        char.ToLowerInvariant(letter) switch
        {
            'a' or '\u0623' or '\u0627' => 1,
            'b' or '\u0628' => 2,
            'c' or '\u062C' => 3,
            'd' or '\u062F' => 4,
            '\u0647' => 5,
            _ => 0
        };

    private static IEnumerable<DetectedField> Choices(
        List<Line> lines,
        double typical,
        double pageWidthPoints,
        double pageHeightPoints,
        string pageKey)
    {
        var groups = 0;
        var lastOrder = 0;
        var lastBottom = double.NegativeInfinity;
        var key = string.Empty;
        var results = new List<DetectedField>();

        foreach (var line in lines)
        {
            var markers = new List<(PageWord Word, char Letter)>();

            for (var index = 0; index < line.Words.Count; index++)
            {
                var word = line.Words[index];

                if (IsOptionMarker(word.Text, out var letter) &&
                    (index == 0 || word.Left - line.Words[index - 1].Right > typical * 1.5 ||
                     index == line.Words.Count - 1))
                {
                    markers.Add((word, letter));
                }
            }

            if (markers.Count == 0)
            {
                continue;
            }

            foreach (var (word, letter) in markers
                         .OrderBy(marker => marker.Word.Left, Comparer<double>.Default))
            {
                var order = OrderOf(letter);

                // A new question starts when the letters restart or a big gap passed.
                var startsNew = key.Length == 0 ||
                                order <= lastOrder ||
                                line.Top - lastBottom > typical * 3.5;

                if (startsNew)
                {
                    groups++;
                    key = $"{pageKey}g{groups}";
                }

                lastOrder = order;

                var size = Math.Max(word.Height, typical) * 1.25;
                var width = size * pageHeightPoints / Math.Max(pageWidthPoints, 1);
                var centreX = (word.Left + word.Right) / 2;

                results.Add(new DetectedField(
                    EbookFieldKind.Choice,
                    Math.Clamp(centreX - width / 2, 0, 1 - width),
                    Math.Max(word.MidY - size / 2, 0),
                    width,
                    size,
                    letter.ToString(),
                    key));
            }

            lastBottom = line.Bottom;
        }

        // A lone "a)" is probably a list item, not a question.
        return results
            .GroupBy(field => field.GroupKey)
            .Where(group => group.Count() >= 2)
            .SelectMany(group => group);
    }
}
