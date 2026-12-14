using System.ComponentModel.DataAnnotations;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using ClassBridge.Client.Contracts;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace ClassBridge.Services;

// Takes the written text out of an uploaded file (text, PDF or Word).
internal static class BankFileReader
{
    // Word files are zip files: this is the most one part may unpack to.
    private const int MaxPartCharacters = 20_000_000;
    private const int MaxPages = 300;

    private static readonly XNamespace W =
        "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    static BankFileReader() =>
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static BankImportRequest Read(BankFileRequest file)
    {
        var content = file.Content ?? [];

        if (content.Length == 0)
        {
            throw new ValidationException("The file is empty.");
        }

        if (content.Length > BankFiles.MaxBytes)
        {
            throw new ValidationException(
                "The file is too large (10 MB at most).");
        }

        var extension = Path.GetExtension(file.FileName ?? string.Empty)
            .ToLowerInvariant();

        var text = extension switch
        {
            ".txt" or ".md" or ".csv" => ReadPlainText(content),
            ".pdf" => ReadPdf(content),
            ".docx" => ReadWord(content),
            _ => throw new ValidationException(
                "This file type cannot be read. Use a text (.txt), PDF, " +
                "Word (.docx) or CSV file. Older documents can be opened " +
                "and saved as .docx or PDF first.")
        };

        text = text.Replace("\r\n", "\n").Replace('\r', '\n').Trim();

        if (text.Length == 0)
        {
            throw new ValidationException(extension == ".pdf"
                ? "This PDF has no text in it. It is probably a scan or " +
                  "photos of pages. Use a PDF made from a document instead."
                : "No text was found in this file.");
        }

        return new BankImportRequest
        {
            Text = text,
            IsTable = extension == ".csv"
        };
    }

    // ---- text ----

    private static string ReadPlainText(byte[] content)
    {
        string text;

        if (content is [0xFF, 0xFE, ..] or [0xFE, 0xFF, ..])
        {
            using var reader = new StreamReader(
                new MemoryStream(content),
                Encoding.UTF8,
                detectEncodingFromByteOrderMarks: true);

            text = reader.ReadToEnd();
        }
        else
        {
            try
            {
                text = new UTF8Encoding(false, throwOnInvalidBytes: true)
                    .GetString(content);
            }
            catch (DecoderFallbackException)
            {
                // Older Arabic Windows files.
                text = Encoding.GetEncoding(1256).GetString(content);
            }
        }

        if (text.Contains('\0'))
        {
            throw new ValidationException("This is not a text file.");
        }

        return text.TrimStart('﻿');
    }

    // ---- Word ----

    private static string ReadWord(byte[] content)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(content));

            var document = LoadPart(zip, "word/document.xml")
                ?? throw new InvalidDataException();

            var lists = new WordLists(
                LoadPart(zip, "word/numbering.xml"),
                LoadPart(zip, "word/styles.xml"));

            var builder = new StringBuilder();

            foreach (var paragraph in document.Descendants(W + "p"))
            {
                // A text box inside a paragraph is read as its own paragraph.
                var line = new StringBuilder();

                foreach (var node in paragraph.Descendants())
                {
                    if (node.Ancestors(W + "p").First() != paragraph ||
                        node.Ancestors(W + "del").Any())
                    {
                        continue;
                    }

                    if (node.Name == W + "t")
                    {
                        line.Append(node.Value);
                    }
                    else if (node.Name == W + "tab" &&
                             node.Parent?.Name == W + "r")
                    {
                        line.Append(' ');
                    }
                    else if (node.Name == W + "br" || node.Name == W + "cr")
                    {
                        line.Append('\n');
                    }
                }

                var text = line.ToString();

                // Word keeps "1." and "a)" of a list outside the text.
                if (!string.IsNullOrWhiteSpace(text))
                {
                    builder.Append(lists.LabelOf(paragraph));
                }

                builder.Append(text).Append('\n');
            }

            return builder.ToString();
        }
        catch (Exception exception) when (
            exception is InvalidDataException or XmlException or IOException)
        {
            throw new ValidationException(
                "This Word file could not be opened. It may be damaged or " +
                "protected with a password.");
        }
    }

    private static XDocument? LoadPart(ZipArchive zip, string name)
    {
        var entry = zip.GetEntry(name);

        if (entry is null)
        {
            return null;
        }

        using var stream = entry.Open();

        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaxPartCharacters
        });

        return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }

    // Works out the number Word shows in front of a list paragraph.
    private sealed class WordLists
    {
        private readonly Dictionary<(string List, int Level), string> _formats = [];
        private readonly Dictionary<string, string> _abstractOf = [];
        private readonly Dictionary<string, (string List, int Level)> _styles = [];
        private readonly Dictionary<(string List, int Level), int> _counters = [];

        public WordLists(XDocument? numbering, XDocument? styles)
        {
            foreach (var level in numbering?.Descendants(W + "lvl") ?? [])
            {
                if (level.Parent is { } list && list.Name == W + "abstractNum")
                {
                    _formats[(Attribute(list, "abstractNumId"),
                            Number(Attribute(level, "ilvl")))] =
                        Attribute(level.Element(W + "numFmt"), "val");
                }
            }

            foreach (var number in numbering?.Descendants(W + "num") ?? [])
            {
                _abstractOf[Attribute(number, "numId")] =
                    Attribute(number.Element(W + "abstractNumId"), "val");
            }

            foreach (var style in styles?.Descendants(W + "style") ?? [])
            {
                var properties = style.Element(W + "pPr")?.Element(W + "numPr");

                if (properties is not null)
                {
                    _styles[Attribute(style, "styleId")] = Read(properties);
                }
            }
        }

        public string LabelOf(XElement paragraph)
        {
            var properties = paragraph.Element(W + "pPr");
            (string List, int Level) place;

            if (properties?.Element(W + "numPr") is { } direct)
            {
                place = Read(direct);
            }
            else if (!_styles.TryGetValue(
                         Attribute(properties?.Element(W + "pStyle"), "val"),
                         out place))
            {
                return string.Empty;
            }

            if (!_abstractOf.TryGetValue(place.List, out var definition) ||
                !_formats.TryGetValue((definition, place.Level), out var format))
            {
                return string.Empty;
            }

            foreach (var deeper in _counters.Keys
                         .Where(key => key.List == place.List &&
                                       key.Level > place.Level)
                         .ToList())
            {
                _counters.Remove(deeper);
            }

            var count = _counters.GetValueOrDefault(place) + 1;
            _counters[place] = count;

            return format switch
            {
                "bullet" or "none" => string.Empty,
                "lowerLetter" or "upperLetter" when count <= 26 =>
                    $"{(char)('A' + count - 1)}) ",
                "arabicAlpha" or "arabicAbjad" when count <= 6 =>
                    $"{"أبجدهو"[count - 1]}) ",
                _ => $"{count}. "
            };
        }

        private static (string List, int Level) Read(XElement properties) =>
            (Attribute(properties.Element(W + "numId"), "val"),
                Number(Attribute(properties.Element(W + "ilvl"), "val")));

        private static string Attribute(XElement? element, string name) =>
            element?.Attribute(W + name)?.Value ?? string.Empty;

        private static int Number(string value) =>
            int.TryParse(value, out var number) ? number : 0;
    }

    // ---- PDF ----

    private static string ReadPdf(byte[] content)
    {
        try
        {
            using var document = PdfDocument.Open(content);

            if (document.NumberOfPages > MaxPages)
            {
                throw new ValidationException(
                    $"The PDF has more than {MaxPages} pages. Split it into " +
                    "smaller files.");
            }

            var builder = new StringBuilder();

            foreach (var page in document.GetPages())
            {
                AppendPage(builder, page);
            }

            return builder.ToString();
        }
        catch (Exception exception) when (exception is not ValidationException)
        {
            // The library reports damaged and protected files in many ways.
            throw new ValidationException(
                "This PDF could not be opened. It may be damaged or " +
                "protected with a password.");
        }
    }

    private static void AppendPage(StringBuilder builder, Page page)
    {
        var line = new List<Word>();
        double baseline = 0;

        foreach (var word in page.GetWords())
        {
            var bottom = word.Letters[0].StartBaseLine.Y;
            var size = Math.Max(word.Letters[0].PointSize, 1);

            if (line.Count > 0 && Math.Abs(bottom - baseline) > size * 0.5)
            {
                builder.Append(JoinLine(line)).Append('\n');

                // A clear gap between two lines is an empty line.
                if (Math.Abs(bottom - baseline) > size * 2)
                {
                    builder.Append('\n');
                }

                line.Clear();
            }

            if (line.Count == 0)
            {
                baseline = bottom;
            }

            line.Add(word);
        }

        if (line.Count > 0)
        {
            builder.Append(JoinLine(line)).Append('\n');
        }
    }

    private static string JoinLine(List<Word> words)
    {
        if (!words.Any(word => word.Text.Any(IsArabic)))
        {
            return string.Join(' ', words.Select(word => word.Text));
        }

        // Arabic in a PDF is stored the way it is drawn. Put every piece in
        // its place from left to right, then turn it into reading order.
        var pieces = new List<string>();

        foreach (var word in words.OrderBy(word => word.BoundingBox.Left))
        {
            if (pieces.Count > 0)
            {
                pieces.Add(" ");
            }

            pieces.AddRange(word.Letters
                .OrderBy(letter => letter.StartBaseLine.X)
                .Select(letter => letter.Value));
        }

        return ToReadingOrder(pieces);
    }

    internal static string ToReadingOrder(IReadOnlyList<string> drawn)
    {
        var arabic = drawn.Count(piece => piece.Any(IsArabic));
        var latin = drawn.Count(piece => piece.Any(char.IsAsciiLetter));
        var rightToLeft = arabic >= latin;

        var pieces = rightToLeft ? drawn.Reverse().ToList() : drawn.ToList();
        var result = new StringBuilder();

        // The pieces that run against the direction of the line are turned
        // around again, together with what sits between them.
        bool Against(string piece) => rightToLeft
            ? piece.Any(letter => char.IsAsciiLetter(letter) || char.IsDigit(letter))
            : piece.Any(IsArabic);

        bool With(string piece) => rightToLeft
            ? piece.Any(IsArabic)
            : piece.Any(letter => char.IsAsciiLetter(letter) || char.IsDigit(letter));

        for (var index = 0; index < pieces.Count; index++)
        {
            if (!Against(pieces[index]))
            {
                result.Append(rightToLeft ? Mirror(pieces[index]) : pieces[index]);
                continue;
            }

            var end = index;

            for (var next = index + 1;
                 next < pieces.Count && !With(pieces[next]);
                 next++)
            {
                if (Against(pieces[next]))
                {
                    end = next;
                }
            }

            for (var position = end; position >= index; position--)
            {
                result.Append(rightToLeft
                    ? pieces[position]
                    : Mirror(pieces[position]));
            }

            index = end;
        }

        return string.Concat(result.ToString().Select(Plain));
    }

    private static string Mirror(string piece) => piece switch
    {
        "(" => ")",
        ")" => "(",
        "[" => "]",
        "]" => "[",
        _ => piece
    };

    // The drawn shapes of Arabic letters become the letters themselves.
    private static string Plain(char letter) => letter switch
    {
        >= 'ﭐ' and <= '﷿' or >= 'ﹰ' and <= 'ﻼ' =>
            letter.ToString()
                .Normalize(NormalizationForm.FormKC)
                .Replace('ی', 'ي')
                .Replace('ھ', 'ه'),
        'ی' => "ي",
        'ھ' => "ه",
        _ => letter.ToString()
    };

    private static bool IsArabic(char letter) =>
        letter is (>= '؀' and <= 'ۿ' and not (>= '٠' and <= '٩'))
            or (>= 'ﭐ' and <= '﷿')
            or (>= 'ﹰ' and <= 'ﻼ');
}
