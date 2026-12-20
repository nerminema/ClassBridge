using System.Globalization;
using System.Text;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;

namespace ClassBridge.Services.Ebooks;

// Reads the words and thin drawn lines of one PDF page for the detector, in
// fractions of the page from the top left.
public static class PdfPageReader
{
    public sealed record Result(List<PageWord> Words, List<PageRule> Rules, List<PageBar> Bars);

    public static Result Read(Page page)
    {
        var words = new List<PageWord>();
        var rules = new List<PageRule>();
        var bars = new List<PageBar>();

        var box = page.CropBox.Bounds;

        // Rotated pages are shown but not scanned: their coordinates would
        // need turning first.
        if (page.Rotation.Value != 0 || box.Width <= 0 || box.Height <= 0)
        {
            return new Result(words, rules, bars);
        }

        double X(double x) => Math.Clamp((x - box.Left) / box.Width, 0, 1);
        double Y(double y) => Math.Clamp((box.Top - y) / box.Height, 0, 1);

        foreach (var word in page.GetWords())
        {
            // Arabic often comes out as presentation forms (ﺔﻠﻣﺟﻟا); NFKC
            // turns them back into ordinary letters.
            var text = word.Text.Normalize(NormalizationForm.FormKC);

            // A word that is only a vowel mark (ً ُ) is not a word.
            if (text.All(ch => CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark ||
                               char.IsWhiteSpace(ch)))
            {
                continue;
            }

            var rect = word.BoundingBox;

            // Some fonts report glyph boxes far too small (1.5pt for 11pt
            // text), so the line box comes from the font size and baseline.
            var size = word.Letters.Count > 0 ? word.Letters.Max(letter => letter.PointSize) : 0;
            double top, bottom;

            if (size >= 2 && word.Letters.Count > 0)
            {
                var baseline = word.Letters.Average(letter => letter.StartBaseLine.Y);
                top = Math.Max(baseline + size * 0.8, rect.Top);
                bottom = Math.Min(baseline - size * 0.25, rect.Bottom);
            }
            else
            {
                top = rect.Top;
                bottom = rect.Bottom;
            }

            words.Add(new PageWord(text, X(rect.Left), Y(top), X(rect.Right), Y(bottom)));
        }

        foreach (var path in page.Paths)
        {
            if (!path.IsFilled && !path.IsStroked)
            {
                continue;
            }

            if (path.GetBoundingRectangle() is not { } rect)
            {
                continue;
            }

            var thickness = path.IsStroked ? Math.Max(path.LineWidth, 0) : 0;
            var height = rect.Height + thickness;
            var width = rect.Width + thickness;

            if (height <= 2.2 && rect.Width >= 0.4)
            {
                rules.Add(new PageRule(X(rect.Left), X(rect.Right), Y((rect.Top + rect.Bottom) / 2)));
            }
            else if (width <= 2.2 && rect.Height >= 6)
            {
                bars.Add(new PageBar(X((rect.Left + rect.Right) / 2), Y(rect.Top), Y(rect.Bottom)));
            }
            else if (path.IsStroked && !path.IsFilled && rect.Height >= 6 && rect.Width >= 6)
            {
                // An outlined box (table cell): its sides are borders.
                bars.Add(new PageBar(X(rect.Left), Y(rect.Top), Y(rect.Bottom)));
                bars.Add(new PageBar(X(rect.Right), Y(rect.Top), Y(rect.Bottom)));
            }
        }

        return new Result(words, rules, bars);
    }
}
