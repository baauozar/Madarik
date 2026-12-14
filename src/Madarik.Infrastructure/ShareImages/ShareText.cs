using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace Madarik.Infrastructure.ShareImages;

/// <summary>The four faces of the card: Readex Pro for Arabic letters, Geist for Latin ones (the site's unicode-range split).</summary>
internal enum ShareWeight { Regular, Medium, SemiBold, Mono }

/// <summary>A piece of one paragraph with its own colour and weight ("with" muted, the name dark).</summary>
internal sealed record ShareSpan(string Text, SKColor Color, ShareWeight Weight = ShareWeight.Regular);

/// <summary>
/// Lays out and draws mixed Arabic and Latin text. HarfBuzz shapes one word at a time (Arabic joining happens inside a word);
/// this class does the small bidi pass the card needs: each word is Arabic (right to left), Latin (left to right) or neutral,
/// a run of Latin words inside an Arabic line stays in its own order, so «لغة C#» never becomes «لغة #C».
/// </summary>
internal static class ShareText
{
    public const string Ellipsis = "…";

    /// <summary>One shaped run of a word in a single script (a word like «و24» has two: the letter and the number).</summary>
    internal sealed record Piece(SKFont Font, SKShaper.Result Shaped, float Width, float Tracking);

    internal sealed record Word(string Text, bool Rtl, SKColor Color, ShareWeight Weight, IReadOnlyList<Piece> Pieces, float Width)
    {
        public SKFont Font => Pieces[0].Font;
        public SKShaper.Result Shaped => Pieces[0].Shaped;
    }

    internal sealed record Line(IReadOnlyList<Word> Words, float Width);

    public static bool IsArabicLetter(char c)
        => c is >= '؀' and <= 'ۿ' or >= 'ݐ' and <= 'ݿ' or >= 'ࢠ' and <= 'ࣿ'
            or >= 'ﭐ' and <= '﷿' or >= 'ﹰ' and <= '﻿';

    /// <summary>Words in reading order, each with its direction resolved against the paragraph's.</summary>
    public static List<Word> Words(IEnumerable<ShareSpan> spans, bool rtlParagraph, float size, float latinTrackingEm = 0)
    {
        var raw = spans
            .SelectMany(span => span.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(text => (Text: text, Span: span, Dir: DirectionOf(text))))
            .ToList();

        var words = new List<Word>(raw.Count);
        for (var i = 0; i < raw.Count; i++)
        {
            var (text, span, dir) = raw[i];
            // A neutral word ("-", "|") takes the paragraph's direction unless it sits between two words of the other one.
            var rtl = dir ?? (rtlParagraph
                ? !(Neighbour(raw, i, -1) == false && Neighbour(raw, i, +1) == false)
                : Neighbour(raw, i, -1) == true && Neighbour(raw, i, +1) == true);
            words.Add(Shape(text, rtl, span.Color, span.Weight, size, rtl ? 0 : latinTrackingEm));
        }
        return words;
    }

    /// <summary>
    /// Shapes a word. HarfBuzz does no bidi of its own: a word mixing Arabic letters with digits or Latin letters is split
    /// into pieces of one script each, so the number in «و24» keeps its order.
    /// </summary>
    public static Word Shape(string text, bool rtl, SKColor color, ShareWeight weight, float size, float trackingEm = 0)
    {
        var pieces = ScriptPieces(text)
            .Select(piece =>
            {
                var arabic = piece.Arabic ?? rtl;
                var typeface = ShareFonts.For(weight, arabic);
                var font = new SKFont(typeface, size) { Subpixel = true, Edging = SKFontEdging.SubpixelAntialias };
                var shaped = ShareFonts.ShaperFor(typeface).Shape(piece.Text, font);
                var tracking = arabic ? 0 : trackingEm * size;
                return new Piece(font, shaped, shaped.Width + tracking * Math.Max(0, shaped.Codepoints.Length - 1), tracking);
            })
            .ToList();
        return new Word(text, rtl, color, weight, pieces, pieces.Sum(p => p.Width));
    }

    /// <summary>The word cut where the script changes; a neutral character (":", "#", "…") stays with the piece before it.</summary>
    private static List<(string Text, bool? Arabic)> ScriptPieces(string text)
    {
        var pieces = new List<(string Text, bool? Arabic)>();
        var start = 0;
        bool? current = null;
        for (var i = 0; i < text.Length; i++)
        {
            bool? kind = IsArabicLetter(text[i]) ? true : char.IsLetterOrDigit(text[i]) ? false : null;
            if (kind is null || current is null || kind == current)
            {
                current ??= kind;
                continue;
            }
            pieces.Add((text[start..i], current));
            start = i;
            current = kind;
        }
        pieces.Add((text[start..], current));
        return pieces;
    }

    public static float SpaceWidth(bool rtlParagraph, float size)
        => Shape(" ", rtlParagraph, SKColors.Black, ShareWeight.Regular, size).Width;

    /// <summary>Greedy line breaking at spaces; past <paramref name="maxLines"/> the last line is cut at a word and ends with an ellipsis.</summary>
    public static List<Line> Wrap(List<Word> words, float maxWidth, int maxLines, bool rtlParagraph, float size)
    {
        var space = SpaceWidth(rtlParagraph, size);
        var lines = new List<List<Word>>();
        var current = new List<Word>();
        var width = 0f;
        foreach (var word in words)
        {
            var next = current.Count == 0 ? word.Width : width + space + word.Width;
            if (current.Count > 0 && next > maxWidth)
            {
                lines.Add(current);
                current = [word];
                width = word.Width;
            }
            else
            {
                current.Add(word);
                width = next;
            }
        }
        if (current.Count > 0)
            lines.Add(current);

        if (lines.Count > maxLines)
        {
            lines = lines.Take(maxLines).ToList();
            // The ellipsis joins the last word that still fits (no space before it).
            var last = lines[^1];
            Word WithEllipsis(Word w) => Shape(w.Text + Ellipsis, w.Rtl, w.Color, w.Weight, size, w.Pieces[0].Tracking / size);
            while (last.Count > 1 && LineWidth(last[..^1], space) + space + WithEllipsis(last[^1]).Width > maxWidth)
                last.RemoveAt(last.Count - 1);
            last[^1] = WithEllipsis(last[^1]);
        }
        return lines.Select(l => new Line(l, LineWidth(l, space))).ToList();
    }

    /// <summary>
    /// Draws one line from its start edge (the right edge of an Arabic paragraph, the left of an English one). Words of the
    /// paragraph's direction are placed one after the other; a run of the other direction is placed as one block whose words
    /// keep their own order inside it.
    /// </summary>
    public static void DrawLine(SKCanvas canvas, Line line, float startEdge, float baseline, bool rtlParagraph, float size)
    {
        foreach (var (word, x) in Place(line, startEdge, rtlParagraph, size))
            Draw(canvas, word, x, baseline);
    }

    /// <summary>Each word with the x of its left edge, in reading order.</summary>
    public static List<(Word Word, float X)> Place(Line line, float startEdge, bool rtlParagraph, float size)
    {
        var placed = new List<(Word, float)>(line.Words.Count);
        var space = SpaceWidth(rtlParagraph, size);
        var cursor = startEdge;
        var i = 0;
        while (i < line.Words.Count)
        {
            var run = line.Words.Skip(i).TakeWhile(w => w.Rtl == line.Words[i].Rtl).ToList();
            i += run.Count;
            var runWidth = run.Sum(w => w.Width) + space * (run.Count - 1);
            var left = rtlParagraph ? cursor - runWidth : cursor;

            // Inside the run: a left-to-right run reads from its left edge, a right-to-left one from its right edge.
            var x = run[0].Rtl ? left + runWidth : left;
            foreach (var word in run)
            {
                if (word.Rtl)
                    x -= word.Width;
                placed.Add((word, x));
                x = word.Rtl ? x - space : x + word.Width + space;
            }
            cursor = rtlParagraph ? left - space : left + runWidth + space;
        }
        return placed;
    }

    public static float LineHeightBaseline(SKFont font, float top, float lineHeight)
    {
        var metrics = font.Metrics;
        return top + (lineHeight - (metrics.Descent - metrics.Ascent)) / 2 - metrics.Ascent;
    }

    private static float LineWidth(List<Word> words, float space) => words.Sum(w => w.Width) + space * Math.Max(0, words.Count - 1);

    /// <summary>The word's pieces in reading order: from its right edge in an Arabic word, from its left edge otherwise.</summary>
    private static void Draw(SKCanvas canvas, Word word, float x, float baseline)
    {
        using var paint = new SKPaint { Color = word.Color, IsAntialias = true };
        var cursor = word.Rtl ? x + word.Width : x;
        foreach (var piece in word.Pieces)
        {
            var left = word.Rtl ? cursor - piece.Width : cursor;
            DrawPiece(canvas, piece, left, baseline, paint);
            cursor = word.Rtl ? left : left + piece.Width;
        }
    }

    private static void DrawPiece(SKCanvas canvas, Piece piece, float x, float baseline, SKPaint paint)
    {
        var count = piece.Shaped.Codepoints.Length;
        if (count == 0)
            return;
        using var builder = new SKTextBlobBuilder();
        var run = builder.AllocatePositionedRun(piece.Font, count);
        var glyphs = run.Glyphs;
        var positions = run.Positions;
        for (var g = 0; g < count; g++)
        {
            glyphs[g] = (ushort)piece.Shaped.Codepoints[g];
            var point = piece.Shaped.Points[g];
            positions[g] = new SKPoint(point.X + piece.Tracking * g, point.Y);
        }
        using var blob = builder.Build();
        if (blob is not null)
            canvas.DrawText(blob, x, baseline, paint);
    }

    /// <summary>true = Arabic, false = Latin (a letter or digit), null = neutral.</summary>
    private static bool? DirectionOf(string word)
        => word.Any(IsArabicLetter) ? true : word.Any(char.IsLetterOrDigit) ? false : null;

    private static bool? Neighbour(List<(string Text, ShareSpan Span, bool? Dir)> raw, int index, int step)
    {
        for (var j = index + step; j >= 0 && j < raw.Count; j += step)
            if (raw[j].Dir is { } dir)
                return dir;
        return null;
    }
}
