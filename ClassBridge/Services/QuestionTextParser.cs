using System.Globalization;
using System.Text.RegularExpressions;
using ClassBridge.Client.Contracts;

namespace ClassBridge.Services;

// Finds the questions, choices and answers inside ordinary written text:
//
//   1. What is the capital of Egypt?
//   A) Cairo
//   B) Aswan
//   Answer: A
//
// Works with Arabic documents too. There "س" starts a question and "ج" gives
// its answer, with or without a number (س: / ج:, س1) / ج1)، س/ / ج/):
//
//   س: ما هي عاصمة مصر؟
//   ج: القاهرة
internal static partial class QuestionTextParser
{
    public sealed class Parsed
    {
        // The line of the text the question starts on.
        public int Line { get; init; }

        public required SaveQuestionRequest Request { get; init; }

        // Why the question cannot be imported, or null.
        public string? Problem { get; set; }

        public bool HasAnswer { get; set; }
    }

    public sealed record Result(List<Parsed> Questions, string? Note);

    // A line this long was most likely broken by the edge of the page.
    private const int WrappedLength = 55;

    private const string ArabicLetters = "أبجدهو";

    [GeneratedRegex(@"^\s*(?<q>(?:question|q|سؤال|السؤال|س)\s*\.?\s*)?(?<n>\d{1,3})\s*(?:[.):\-–،]+(?!\d)\s*|(?<=\p{L}\s*\d{1,3})\s+)(?<text>.*)$",
        RegexOptions.IgnoreCase)]
    private static partial Regex NumberedLine();

    // "س:", "س/", "س1)", "س 2 -", "سؤال:" or "السؤال الأول:". Without a number a
    // dash counts only before a word, so that "س - 3 = 0" stays ordinary maths.
    [GeneratedRegex(@"^\s*(?:(?:ال)?سـ*ؤال|سـ*)\s*(?:(?<n>\d{1,3})\s*(?:[.):/\\\-–،：؛]+(?!\d)|(?=\s+\D))|(?:(?:ال[أا]ول|ال[تث]اني|الثالث|الرابع|الخامس|السادس|السابع|الثامن|التاسع|العاشر)\s*)?(?:[.):/\\：؛]|[\-–](?=\s*\p{L}{2})))\s*(?<text>.*)$")]
    private static partial Regex QuestionMark();

    // "ج:", "ج/", "ج1)", "جـ:" or "جواب:" at the start of a line.
    [GeneratedRegex(@"^\s*(?:ال)?ج(?:ـ*|واب)\s*(?<n>\d{1,3})?\s*(?<sign>[.):/\\\-–：؛])\s*(?<text>.*)$")]
    private static partial Regex AnswerMark();

    // "س: ... ج: ..." written on one line.
    [GeneratedRegex(@"(?<=[\s.?؟!])جـ*\s*\d{0,3}\s*[:：/]\s*")]
    private static partial Regex AnswerMarkInside();

    [GeneratedRegex(@"^\s*(?<mark>\*)?\s*[(\[]?(?<letter>[A-Ha-h]|[أاإبجدهو]ـ?)\s*[)\](.:\-–]\s*(?<text>\S.*)$")]
    private static partial Regex ChoiceLine();

    [GeneratedRegex(@"(?:^|(?<=[\s.?؟!]))(?:(?:the\s+)?(?:(?:correct|model|right)\s+)?(?:answer|ans|solution)|(?:ال)?[إا]جاب[ةه](?:\s+(?:النموذجي[ةه]|الصحيح[ةه]))?|الجواب|الحل)\s*[:：=]\s*",
        RegexOptions.IgnoreCase)]
    private static partial Regex AnswerLabel();

    [GeneratedRegex(@"^\s*(?:answer\s*key|answers|model\s+answers|solutions|[إا]جابات|ال[إا]جابات(?:\s+النموذجي[ةه])?|نموذج\s+ال[إا]جاب[ةه])\s*[:：]?\s*$",
        RegexOptions.IgnoreCase)]
    private static partial Regex AnswerKeyHeading();

    [GeneratedRegex(@"[(\[]\s*(?<n>\d{1,3}(?:\.\d{1,2})?)\s*(?:points?|pts?|marks?|درج[ةه]|درجات|درجتان)\s*[)\]]",
        RegexOptions.IgnoreCase)]
    private static partial Regex PointsTag();

    [GeneratedRegex(@"^\s*(?:points?|marks?|الدرج[ةه])\s*[:：=]\s*(?<n>\d{1,3}(?:\.\d{1,2})?)\s*$",
        RegexOptions.IgnoreCase)]
    private static partial Regex PointsLine();

    [GeneratedRegex(@"\s*(?:\*|✓|✔|\((?:correct|صحيح[ةه]?)\))\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex CorrectTag();

    [GeneratedRegex(@"^[(\[]?(?:[A-Ha-h]|[أاإبجدهو])[)\].]?(?:\s*(?:,|،|;|&|\||/|\+|and|و|\s)\s*[(\[]?(?:[A-Ha-h]|[أاإبجدهو])[)\].]?)*$")]
    private static partial Regex LettersOnly();

    [GeneratedRegex(@"_{3,}|ـ{3,}|\.{5,}|…{2,}")]
    private static partial Regex Blank();

    public static Result Parse(string text)
    {
        var lines = text
            .Replace("\r\n", "\n")
            .Replace('\r', '\n')
            .Split('\n')
            .Select(line => Clean(line).Trim())
            .ToList();

        var drafts = new List<Draft>();
        var skipped = 0;
        var marks = lines.Select(line => QuestionMark().Match(line)).Where(m => m.Success).ToList();
        var marked = marks.Count > 0;

        // With a bare "س:" the marks separate the questions, so numbered lines
        // under them are part of a question or an answer.
        var numbered = marks.All(m => m.Groups["n"].Success) && lines.Any(line =>
            NumberedLine().Match(line) is { Success: true } match &&
            match.Groups["n"].Value is "1" or "01");

        var keyStart = FindAnswerKey(lines);
        var body = keyStart < 0 ? lines.Count : keyStart;

        Draft? current = null;
        var afterGap = true;

        for (var index = 0; index < body; index++)
        {
            var line = lines[index];

            if (line.Length == 0)
            {
                afterGap = true;
                continue;
            }

            if (marked && QuestionMark().Match(line) is { Success: true } mark)
            {
                current = new Draft
                {
                    Line = index + 1,
                    Number = mark.Groups["n"].Success
                        ? int.Parse(mark.Groups["n"].Value)
                        : (current?.Number ?? 0) + 1,
                    Marked = true
                };

                drafts.Add(current);
                line = mark.Groups["text"].Value.Trim();
            }
            else if (numbered)
            {
                var match = NumberedLine().Match(line);

                if (match.Success && StartsQuestion(match, current))
                {
                    current = new Draft
                    {
                        Line = index + 1,
                        Number = int.Parse(match.Groups["n"].Value)
                    };

                    drafts.Add(current);
                    line = match.Groups["text"].Value.Trim();
                }
                else if (current is null)
                {
                    // A title or instructions above the first question.
                    skipped++;
                    continue;
                }
                else if (match.Success && current.HasAnswer &&
                         current.AnswerList == int.Parse(match.Groups["n"].Value))
                {
                    line = match.Groups["text"].Value.Trim();
                }
            }
            else if (marked && current is null)
            {
                // A title above the first "س".
                skipped++;
                continue;
            }
            else if (marked
                ? current!.HasAnswer && afterGap && EndsAsQuestion(line) && !AnswerMark().IsMatch(line)
                : StartsUnnumbered(line, current, afterGap))
            {
                current = new Draft { Line = index + 1 };
                drafts.Add(current);
            }

            AddLine(current!, line);
            afterGap = false;
        }

        if (keyStart >= 0)
        {
            ReadAnswerKey(lines, keyStart + 1, drafts);
        }

        var questions = drafts
            .Where(draft => draft.Text.Length > 0 || draft.Choices.Count > 0)
            .Select(Build)
            .ToList();

        return new Result(
            questions,
            skipped > 0
                ? $"{skipped} line(s) above the first question " +
                  "were left out (titles or instructions)."
                : null);
    }

    private static bool StartsQuestion(Match match, Draft? current)
    {
        if (current is null || match.Groups["q"].Success)
        {
            return true;
        }

        var number = int.Parse(match.Groups["n"].Value);
        var asks = EndsAsQuestion(match.Groups["text"].Value);

        // "Answer:" followed by a numbered list: the list is the answer.
        if (current.HasAnswer && !asks)
        {
            if (current.AnswerList == 0 && current.Answer.Length == 0 && number == 1 ||
                current.AnswerList > 0 && number == current.AnswerList + 1)
            {
                current.AnswerList = number;
                return false;
            }
        }

        // A lower number is part of the text, except 1: a new section.
        return number > current.Number || number == 1;
    }

    private static bool StartsUnnumbered(
        string line,
        Draft? current,
        bool afterGap)
    {
        if (current is null)
        {
            return true;
        }

        if (AnswerLabel().Match(line) is { Success: true, Index: 0 } ||
            AnswerMark().IsMatch(line) ||
            PointsLine().IsMatch(line) ||
            IsNextChoice(line, current))
        {
            return false;
        }

        // Without numbers, an empty line or a new question mark separates
        // one question from the next.
        return afterGap ||
               EndsAsQuestion(line) &&
               (current.HasAnswer || EndsAsQuestion(current.Text));
    }

    private static void AddLine(Draft draft, string line)
    {
        if (PointsLine().Match(line) is { Success: true } points)
        {
            draft.Points = Amount(points);
            return;
        }

        if (!draft.HasAnswer && AnswerMark().Match(line) is { Success: true } mark &&
            IsAnswerMark(mark, line, draft))
        {
            Answered(draft, mark.Groups["text"].Value, line);
            return;
        }

        var label = AnswerLabel().Match(line);

        if (!label.Success && draft.Marked)
        {
            label = AnswerMarkInside().Match(line);
        }

        if (label.Success && !draft.HasAnswer)
        {
            var before = line[..label.Index].Trim();

            if (before.Length > 0)
            {
                AddLine(draft, before);
            }

            Answered(draft, line[(label.Index + label.Length)..], line);
            return;
        }

        if (draft.HasAnswer)
        {
            draft.Answer = Join(draft.Answer, line, draft.LastLength);
            draft.LastLength = line.Length;
            return;
        }

        if (IsNextChoice(line, draft))
        {
            if (draft.Choices.Count == 0)
            {
                draft.ChoiceSign = Sign(line);
            }

            foreach (var choice in SplitChoices(line, draft.Choices.Count))
            {
                draft.Choices.Add(choice);
            }
        }
        else if (draft.Choices.Count > 0)
        {
            var last = draft.Choices[^1];

            draft.Choices[^1] = last with { Text = last.Text + " " + line };
        }
        else
        {
            // Short choices are often written after the question itself.
            var inline = InlineChoices(line);

            if (inline > 0)
            {
                draft.Text = Join(draft.Text, line[..inline].Trim(), draft.LastLength);
                draft.Choices.AddRange(SplitChoices(line[inline..], 0));
            }
            else
            {
                draft.Text = Join(draft.Text, line, draft.LastLength);
            }
        }

        draft.LastLength = line.Length;
    }

    private static void Answered(Draft draft, string answer, string line)
    {
        draft.HasAnswer = true;
        draft.Answer = answer.Trim();
        draft.LastLength = line.Length;
    }

    // "ج" is also the third Arabic choice (أ، ب، ج).
    private static bool IsAnswerMark(Match mark, string line, Draft draft)
    {
        if (!IsNextChoice(line, draft))
        {
            // "ج)" on its own is an answer only under a "س".
            return draft.Marked || mark.Groups["sign"].Value is ":" or "：" or "/";
        }

        // Written like the other choices, it is the third one, unless it only
        // names choices above it, as "ج: ب" does.
        return Sign(line) != draft.ChoiceSign ||
               draft.Marked && LettersOnly().IsMatch(mark.Groups["text"].Value.Trim()) &&
               ChosenIndexes(draft, mark.Groups["text"].Value.Trim()).Count > 0;
    }

    // What follows the letter of a choice line: ")" in "أ)", ":" in "أ:".
    private static char Sign(string line) =>
        line.TrimStart('*', ' ', '(', '[').TrimStart("ABCDEFGHabcdefghأاإبجدهوـ ".ToCharArray()) is [var first, ..]
            ? first
            : ' ';

    private static string Join(string text, string line, int lastLength)
    {
        if (text.Length == 0)
        {
            return line;
        }

        return text + (lastLength >= WrappedLength ? " " : "\n") + line;
    }

    // ---- choices ----

    private static bool IsNextChoice(string line, Draft draft) =>
        !draft.HasAnswer &&
        ChoiceLine().Match(line) is { Success: true } match &&
        LetterIndex(match.Groups["letter"].Value) == draft.Choices.Count;

    private static int InlineChoices(string line)
    {
        var first = Regex.Match(line, @"(?<=\s)[(\[]?[Aaأ][)\]]\s*\S");

        return first.Success &&
               NextChoice(line, first.Index + 1, 1) > 0
            ? first.Index
            : 0;
    }

    // Cuts "A) x  B) y  C) z" into its choices.
    private static List<Choice> SplitChoices(string line, int firstIndex)
    {
        var result = new List<Choice>();
        var start = 0;
        var index = firstIndex;

        while (start < line.Length)
        {
            var next = NextChoice(line, start + 1, index + 1);
            var part = next < 0 ? line[start..] : line[start..next];
            var match = ChoiceLine().Match(part);

            if (!match.Success)
            {
                break;
            }

            var text = match.Groups["text"].Value.Trim();
            var correct = match.Groups["mark"].Success;

            if (text.Length > 1 && text[0] == '*')
            {
                correct = true;
                text = text[1..].Trim();
            }

            if (CorrectTag().Match(text) is { Success: true } tag)
            {
                correct = true;
                text = text[..tag.Index].Trim();
            }

            result.Add(new Choice(text, correct));

            if (next < 0)
            {
                break;
            }

            start = next;
            index++;
        }

        return result;
    }

    private static int NextChoice(string line, int from, int index)
    {
        if (index >= 8)
        {
            return -1;
        }

        var letters = $"{(char)('A' + index)}{(char)('a' + index)}" +
                      (index < ArabicLetters.Length
                          ? ArabicLetters[index].ToString()
                          : string.Empty);

        var match = new Regex($@"(?<=\s)[(\[]?[{letters}][)\].]\s*\S")
            .Match(line, Math.Min(from, line.Length));

        return match.Success ? match.Index : -1;
    }

    private static int LetterIndex(string letter)
    {
        var value = letter[0];

        if (value is >= 'a' and <= 'h')
        {
            return value - 'a';
        }

        if (value is >= 'A' and <= 'H')
        {
            return value - 'A';
        }

        return value is 'ا' or 'إ' ? 0 : ArabicLetters.IndexOf(value);
    }

    // ---- answers at the end of the document ----

    private static int FindAnswerKey(List<string> lines)
    {
        var start = lines.FindLastIndex(line => AnswerKeyHeading().IsMatch(line));

        return start > 0 &&
               lines.Skip(start + 1).Any(line => KeyLine(line).Success)
            ? start
            : -1;
    }

    private static void ReadAnswerKey(
        List<string> lines,
        int from,
        List<Draft> drafts)
    {
        Draft? target = null;
        var lastLength = 0;

        foreach (var line in lines.Skip(from).Where(line => line.Length > 0))
        {
            var match = KeyLine(line);

            if (match.Success)
            {
                var number = int.Parse(match.Groups["n"].Value);

                target = drafts.FirstOrDefault(draft =>
                    draft.Number == number && !draft.HasAnswer);

                if (target is not null)
                {
                    target.HasAnswer = true;
                    target.Answer = AnswerLabel().Replace(
                        match.Groups["text"].Value, string.Empty, 1).Trim();
                }
            }
            else if (target is not null)
            {
                target.Answer = Join(target.Answer, line, lastLength);
            }

            lastLength = line.Length;
        }
    }

    // "1. ..." or "ج1: ..." in the answers at the end.
    private static Match KeyLine(string line) =>
        AnswerMark().Match(line) is { Success: true } mark && mark.Groups["n"].Success
            ? mark
            : NumberedLine().Match(line);

    // ---- one question ----

    private static Parsed Build(Draft draft)
    {
        var text = draft.Text;

        if (draft.Points is null &&
            PointsTag().Match(text) is { Success: true } tag)
        {
            draft.Points = Amount(tag);
            text = text.Remove(tag.Index, tag.Length).Trim();
        }

        var answer = draft.Answer.Trim();

        var request = new SaveQuestionRequest
        {
            Text = text,
            Points = draft.Points is > 0 ? draft.Points.Value : 1
        };

        var parsed = new Parsed
        {
            Line = draft.Line,
            Request = request,
            HasAnswer = answer.Length > 0 || draft.Choices.Any(c => c.IsCorrect)
        };

        if (draft.Choices.Count == 1)
        {
            // A single "A. ..." line is not a list of choices.
            request.Text = $"{text}\n{draft.Choices[0].Text}".Trim();
        }
        else if (draft.Choices.Count > 1)
        {
            BuildChoices(draft, answer, parsed);
            return parsed;
        }

        if (TrueOrFalse(answer) is { } isTrue)
        {
            SetTrueFalse(request, isTrue);
        }
        else if (Blank().IsMatch(request.Text) && answer.Length > 0)
        {
            request.Type = QuestionType.FillBlank;
            request.Options = answer
                .Split(["|", " / "], StringSplitOptions.RemoveEmptyEntries |
                                     StringSplitOptions.TrimEntries)
                .Select(value => new QuestionOptionDto { Text = value, IsCorrect = true })
                .ToList();
        }
        else
        {
            request.Type = QuestionType.Written;
            request.ModelAnswer = answer.Length > 0 ? answer : null;
        }

        return parsed;
    }

    private static void BuildChoices(Draft draft, string answer, Parsed parsed)
    {
        var request = parsed.Request;
        var correct = draft.Choices
            .Select((choice, index) => (choice, index))
            .Where(entry => entry.choice.IsCorrect)
            .Select(entry => entry.index)
            .ToHashSet();

        if (answer.Length > 0)
        {
            var chosen = ChosenIndexes(draft, answer);

            if (chosen.Count == 0)
            {
                parsed.Problem =
                    $"The answer \"{answer}\" is not one of the choices.";
            }
            else
            {
                correct = chosen;
            }
        }
        else if (correct.Count == 0)
        {
            parsed.Problem =
                "The correct choice is missing. Add a line such as " +
                "\"Answer: B\" under the choices.";
        }

        if (draft.Choices.Count == 2 && correct.Count == 1 &&
            TrueOrFalse(draft.Choices[0].Text) is { } first &&
            TrueOrFalse(draft.Choices[1].Text) is { } second &&
            first != second)
        {
            SetTrueFalse(request, correct.Contains(0) == first);
            return;
        }

        request.Type = correct.Count > 1
            ? QuestionType.MultipleChoice
            : QuestionType.SingleChoice;

        request.Options = draft.Choices
            .Select((choice, index) => new QuestionOptionDto
            {
                Text = choice.Text,
                IsCorrect = correct.Contains(index)
            })
            .ToList();
    }

    // "B", "A and C", "B) Cairo" or the text of the choice itself.
    private static HashSet<int> ChosenIndexes(Draft draft, string answer)
    {
        var byText = draft.Choices.FindIndex(choice =>
            Same(choice.Text, answer));

        if (byText >= 0)
        {
            return [byText];
        }

        IEnumerable<int> found;

        if (LettersOnly().IsMatch(answer.Trim().TrimEnd('.')))
        {
            found = Regex.Matches(answer, @"(?<!\p{L})(?:[A-Ha-h]|[أاإبجده]|و(?!\s*[(\[]?\p{L}))(?!\p{L})")
                .Select(match => LetterIndex(match.Value));
        }
        else if (ChoiceLine().Match(answer) is { Success: true } match)
        {
            found = [LetterIndex(match.Groups["letter"].Value)];
        }
        else
        {
            found = [];
        }

        return found
            .Where(index => index >= 0 && index < draft.Choices.Count)
            .ToHashSet();
    }

    private static void SetTrueFalse(SaveQuestionRequest request, bool isTrue)
    {
        request.Type = QuestionType.TrueFalse;
        request.Options =
        [
            new() { Text = "True", IsCorrect = isTrue },
            new() { Text = "False", IsCorrect = !isTrue }
        ];
    }

    private static bool? TrueOrFalse(string text) =>
        string.Concat(text.Where(c => c is not (>= 'ً' and <= 'ْ')))
            .Trim().Trim('(', ')', '.').Trim().ToLowerInvariant() switch
        {
            "true" or "t" or "صح" or "صواب" or "صحيح" or "صحيحة" or "صحيحه" or "✓" or "✔" or "√" => true,
            "false" or "f" or "خطأ" or "خطا" or "غلط" or "خاطئ" or "خاطئة" or "خاطئه" or "✗" or "✘" or "×" => false,
            _ => null
        };

    private static bool Same(string left, string right) =>
        string.Equals(
            left.Trim().TrimEnd('.'),
            right.Trim().TrimEnd('.'),
            StringComparison.OrdinalIgnoreCase);

    private static bool EndsAsQuestion(string text) =>
        PointsTag().Replace(text, string.Empty).TrimEnd() is { Length: > 0 } value &&
        value[^1] is '?' or '؟';

    private static decimal Amount(Match match) =>
        decimal.Parse(match.Groups["n"].Value, CultureInfo.InvariantCulture);

    // Western digits, and without the invisible direction marks that Word and
    // PDF files put around Arabic.
    private static string Clean(string line) =>
        string.Concat(line
            .Where(letter => letter is not ('‎' or '‏' or '؜' or '﻿'
                or (>= '‪' and <= '‮') or (>= '⁦' and <= '⁩')))
            .Select(letter =>
                letter is >= '٠' and <= '٩' ? (char)('0' + letter - '٠') :
                letter is >= '۰' and <= '۹' ? (char)('0' + letter - '۰') : letter));

    private sealed record Choice(string Text, bool IsCorrect);

    private sealed class Draft
    {
        public int Line { get; init; }

        public int Number { get; init; }

        // Opened by "س".
        public bool Marked { get; init; }

        public char ChoiceSign { get; set; }

        public string Text { get; set; } = string.Empty;

        public List<Choice> Choices { get; } = [];

        public bool HasAnswer { get; set; }

        public string Answer { get; set; } = string.Empty;

        // The last number of a numbered list inside the answer.
        public int AnswerList { get; set; }

        public decimal? Points { get; set; }

        public int LastLength { get; set; }
    }
}
