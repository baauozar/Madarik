using System.Globalization;
using Madarik.Domain.Common;
using SkiaSharp;
using Svg.Skia;

namespace Madarik.Infrastructure.ShareImages;

/// <summary>What one share card shows, in one language. <see cref="Cover"/> is the cover file (SVG or a raster image), or null.</summary>
public sealed record CourseShareCard(
    bool Arabic,
    string Title,
    string Category,
    string InstructorName,
    int LessonCount,
    int DurationMinutes,
    decimal Price,
    byte[]? Cover,
    bool CoverIsSvg);

/// <summary>
/// Draws the 1200 × 630 course share image: the light paper
/// with notebook rules and the margin line in both languages, the text block on the start side and the cover on the end side.
/// </summary>
public static class CourseShareImageRenderer
{
    public const int Width = 1200;
    public const int Height = 630;

    private static readonly SKColor Paper = SKColor.Parse("#F4EFE6");
    private static readonly SKColor Ink = SKColor.Parse("#222831");
    private static readonly SKColor Muted = SKColor.Parse("#675E50");
    private static readonly SKColor Sand = SKColor.Parse("#948979");

    private const float TextStart = 136;    // from the start edge
    private const float TextWidth = 640;
    private const float Top = 72;
    private const float Bottom = 64;

    /// <summary>The PNG bytes.</summary>
    public static byte[] Render(CourseShareCard card)
    {
        using var surface = SKSurface.Create(new SKImageInfo(Width, Height, SKColorType.Rgba8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb()));
        var canvas = surface.Canvas;
        var rtl = card.Arabic;

        DrawPaper(canvas, rtl);
        DrawCover(canvas, card, rtl);
        DrawBrand(canvas, rtl);
        DrawTextBlock(canvas, card, rtl);

        using var image = surface.Snapshot();
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    /// <summary>The title as laid out: the size used and the lines (for the tests: three lines at most, ellipsis at a word).</summary>
    internal static (float Size, List<ShareText.Line> Lines) LayoutTitle(string title, bool rtl)
    {
        var (size, tracking) = rtl ? (60f, 0f) : (64f, -0.02f);
        var lines = ShareText.Wrap(ShareText.Words([new ShareSpan(title, Ink, rtl ? ShareWeight.Medium : ShareWeight.SemiBold)], rtl, size, tracking),
            TextWidth, int.MaxValue, rtl, size);
        if (lines.Count <= 2)
            return (size, lines);

        size = rtl ? 50f : 52f;
        return (size, ShareText.Wrap(ShareText.Words([new ShareSpan(title, Ink, rtl ? ShareWeight.Medium : ShareWeight.SemiBold)], rtl, size, tracking),
            TextWidth, 3, rtl, size));
    }

    private static float StartX(bool rtl, float fromStart) => rtl ? Width - fromStart : fromStart;

    private static void DrawPaper(SKCanvas canvas, bool rtl)
    {
        canvas.Clear(Paper);
        using var rule = new SKPaint { Color = Sand.WithAlpha(56), StrokeWidth = 1, IsAntialias = false };
        for (var y = 42; y < Height; y += 42)
            canvas.DrawLine(0, y + 0.5f, Width, y + 0.5f, rule);

        using var margin = new SKPaint { Color = Sand.WithAlpha(140), StrokeWidth = 2, IsAntialias = true };
        var x = StartX(rtl, 96);
        canvas.DrawLine(x, 0, x, Height, margin);

        // The faint 300px orbit in the end-top corner (top -150, end -110).
        var orbitLeft = rtl ? -110f : Width + 110f - 300f;
        DrawOrbit(canvas, orbitLeft, -150, 300, Sand.WithAlpha(140), strokeUnits: 0.5f, withMoon: false);
    }

    /// <summary>The «مدار» orbit mark in its 28-unit box: two rings and, for the logo, the small moon.</summary>
    private static void DrawOrbit(SKCanvas canvas, float left, float top, float size, SKColor color, float strokeUnits, bool withMoon)
    {
        var scale = size / 28f;
        using var ring = new SKPaint { Color = color, Style = SKPaintStyle.Stroke, StrokeWidth = strokeUnits * scale, IsAntialias = true };
        canvas.DrawCircle(left + 14 * scale, top + 14 * scale, 11 * scale, ring);
        using var inner = new SKPaint
        {
            Color = color.WithAlpha((byte)(color.Alpha * (withMoon ? 0.5f : 0.6f))),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = strokeUnits * scale,
            IsAntialias = true
        };
        canvas.DrawCircle(left + 14 * scale, top + 14 * scale, 5.5f * scale, inner);
        if (withMoon)
        {
            using var moon = new SKPaint { Color = color, Style = SKPaintStyle.Fill, IsAntialias = true };
            canvas.DrawCircle(left + 21.8f * scale, top + 6.2f * scale, 2.6f * scale, moon);
        }
    }

    private static void DrawBrand(SKCanvas canvas, bool rtl)
    {
        const float mark = 44;
        var start = StartX(rtl, TextStart);
        DrawOrbit(canvas, rtl ? start - mark : start, Top, mark, Ink, strokeUnits: 1.6f, withMoon: true);

        var name = ShareText.Shape("مدارك", rtl: true, Ink, ShareWeight.SemiBold, 36);
        var cursor = rtl ? start - mark - 12 : start + mark + 12;
        var line = new ShareText.Line([name], name.Width);
        var baseline = ShareText.LineHeightBaseline(name.Font, Top, mark);
        ShareText.DrawLine(canvas, line, cursor, baseline, rtl, 36);
        if (rtl)
            return;

        // English adds "Madarik" after a 2px divider.
        cursor += name.Width + 14;
        using var divider = new SKPaint { Color = Sand.WithAlpha(140), StrokeWidth = 2, IsAntialias = true };
        canvas.DrawLine(cursor, Top + 10, cursor, Top + mark - 10, divider);
        var latin = ShareText.Shape("Madarik", rtl: false, Muted, ShareWeight.Regular, 22);
        ShareText.DrawLine(canvas, new ShareText.Line([latin], latin.Width), cursor + 14,
            ShareText.LineHeightBaseline(latin.Font, Top, mark), rtlParagraph: false, 22);
    }

    /// <summary>Category, title, instructor and the meta chips, bottom-aligned above the 64px bottom margin.</summary>
    private static void DrawTextBlock(SKCanvas canvas, CourseShareCard card, bool rtl)
    {
        var start = StartX(rtl, TextStart);

        // Chips (lessons, length, price), Geist Mono 22px with Readex for Arabic letters.
        const float chipSize = 22, chipPadX = 14, chipPadY = 6, chipGap = 10;
        var chipLineHeight = MathF.Round(chipSize * 1.3f);
        var chipHeight = chipLineHeight + chipPadY * 2;
        var chipTop = Height - Bottom - chipHeight;
        var chipCursor = start;
        using var chipBorder = new SKPaint { Color = Sand, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f, IsAntialias = true };
        foreach (var chip in Chips(card))
        {
            var words = ShareText.Words([new ShareSpan(chip, Ink, ShareWeight.Mono)], rtl, chipSize);
            var line = ShareText.Wrap(words, float.MaxValue, 1, rtl, chipSize)[0];
            var boxWidth = line.Width + chipPadX * 2;
            var left = rtl ? chipCursor - boxWidth : chipCursor;
            canvas.DrawRoundRect(new SKRoundRect(new SKRect(left, chipTop, left + boxWidth, chipTop + chipHeight), 6), chipBorder);
            ShareText.DrawLine(canvas, line, rtl ? left + boxWidth - chipPadX : left + chipPadX,
                ShareText.LineHeightBaseline(line.Words[0].Font, chipTop + chipPadY, chipLineHeight), rtl, chipSize);
            chipCursor = rtl ? left - chipGap : left + boxWidth + chipGap;
        }

        // "with Omar Barakat" / «مع عمر بركات»: the word muted, the name dark and medium.
        const float bySize = 26, byLineHeight = 36;
        var byTop = chipTop - 22 - byLineHeight;
        var by = ShareText.Wrap(ShareText.Words(
            [new ShareSpan(rtl ? "مع" : "with", Muted), new ShareSpan(card.InstructorName, Ink, ShareWeight.Medium)], rtl, bySize),
            TextWidth, 1, rtl, bySize)[0];
        ShareText.DrawLine(canvas, by, start, ShareText.LineHeightBaseline(by.Words[0].Font, byTop, byLineHeight), rtl, bySize);

        // Title: 64/72 (en) or 60/81 (ar); above two lines 52 (en) or 50 (ar); three lines at most.
        var (titleSize, titleLines) = LayoutTitle(card.Title, rtl);
        var titleLineHeight = MathF.Round(titleSize * (rtl ? 1.35f : 1.125f));
        var titleTop = byTop - 18 - titleLineHeight * titleLines.Count;
        for (var i = 0; i < titleLines.Count; i++)
        {
            var top = titleTop + titleLineHeight * i;
            ShareText.DrawLine(canvas, titleLines[i], start,
                ShareText.LineHeightBaseline(titleLines[i].Words[0].Font, top, titleLineHeight), rtl, titleSize);
        }

        // Category: one line, muted.
        if (string.IsNullOrWhiteSpace(card.Category))
            return;
        const float categorySize = 24, categoryLineHeight = 34;
        var categoryTop = titleTop - 14 - categoryLineHeight;
        var category = ShareText.Wrap(ShareText.Words([new ShareSpan(card.Category, Muted)], rtl, categorySize), TextWidth, 1, rtl, categorySize)[0];
        ShareText.DrawLine(canvas, category, start, ShareText.LineHeightBaseline(category.Words[0].Font, categoryTop, categoryLineHeight), rtl, categorySize);
    }

    /// <summary>Lessons, length and price, with Western digits and the Arabic counted forms.</summary>
    internal static IEnumerable<string> Chips(CourseShareCard card)
    {
        var lessons = card.LessonCount;
        yield return card.Arabic
            ? ArabicCount.Pick(lessons, "درس واحد", "درسان", $"{lessons} دروس", $"{lessons} درساً")
            : lessons == 1 ? "1 lesson" : $"{lessons} lessons";

        if (card.DurationMinutes > 0)
            yield return Length(card.DurationMinutes, card.Arabic);

        yield return card.Price <= 0
            ? (card.Arabic ? "مجاني" : "Free")
            : "$" + card.Price.ToString(card.Price == decimal.Truncate(card.Price) ? "0" : "0.00", CultureInfo.InvariantCulture);
    }

    internal static string Length(int minutes, bool arabic)
    {
        var (h, m) = (minutes / 60, minutes % 60);
        if (!arabic)
            return h == 0 ? $"{m} min" : m == 0 ? $"{h} hr" : $"{h} hr {m} min";

        var hours = ArabicCount.Pick(h, "ساعة واحدة", "ساعتان", $"{h} ساعات", $"{h} ساعة");
        var mins = ArabicCount.Pick(m, "دقيقة واحدة", "دقيقتان", $"{m} دقائق", $"{m} دقيقة");
        return h == 0 ? mins : m == 0 ? hours : $"{hours} و{mins}";
    }

    /// <summary>The cover at 380px wide, 64px from the end edge, 130px from the top. A cover that cannot be read is left out.</summary>
    private static void DrawCover(SKCanvas canvas, CourseShareCard card, bool rtl)
    {
        if (card.Cover is not { Length: > 0 } bytes)
            return;
        const float width = 380, top = 130, maxHeight = 300;
        var left = rtl ? 64f : Width - 64f - width;
        try
        {
            if (card.CoverIsSvg)
            {
                using var svg = new SKSvg();
                using var stream = new MemoryStream(bytes);
                var picture = svg.Load(stream);
                if (picture is null || picture.CullRect.Width <= 0)
                    return;
                var scale = width / picture.CullRect.Width;
                canvas.Save();
                canvas.Translate(left, top);
                canvas.Scale(scale);
                canvas.Translate(-picture.CullRect.Left, -picture.CullRect.Top);
                canvas.DrawPicture(picture);
                canvas.Restore();
                return;
            }

            using var bitmap = SKBitmap.Decode(bytes);
            if (bitmap is null || bitmap.Width == 0)
                return;
            var height = Math.Min(maxHeight, width * bitmap.Height / bitmap.Width);
            var target = new SKRect(left, top, left + width, top + height);
            // Cover-fit: crop the middle of the image to the target's shape.
            var sourceHeight = bitmap.Width * height / width;
            var source = sourceHeight <= bitmap.Height
                ? new SKRect(0, (bitmap.Height - sourceHeight) / 2, bitmap.Width, (bitmap.Height + sourceHeight) / 2)
                : new SKRect(0, 0, bitmap.Width, bitmap.Height);
            using var image = SKImage.FromBitmap(bitmap);
            canvas.Save();
            canvas.ClipRoundRect(new SKRoundRect(target, 12), antialias: true);
            canvas.DrawImage(image, source, target, new SKSamplingOptions(SKCubicResampler.Mitchell));
            canvas.Restore();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or FormatException or System.Xml.XmlException)
        {
            // A broken cover never stops the card: it is drawn without art.
        }
    }
}
