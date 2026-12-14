using System.Collections.Concurrent;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace Madarik.Infrastructure.ShareImages;

/// <summary>
/// The card's fonts, embedded in this assembly (ShareImages/Fonts, SIL OFL): static Geist, Geist Mono and Readex Pro instances.
/// No system font is ever used, so the image looks the same on Windows and in the Linux container (which has no fonts).
/// </summary>
internal static class ShareFonts
{
    private static readonly Lazy<IReadOnlyDictionary<string, SKTypeface>> Faces = new(() => new Dictionary<string, SKTypeface>
    {
        ["Geist-Regular"] = Load("Geist-Regular"),
        ["Geist-Medium"] = Load("Geist-Medium"),
        ["Geist-SemiBold"] = Load("Geist-SemiBold"),
        ["GeistMono-Regular"] = Load("GeistMono-Regular"),
        ["ReadexPro-Regular"] = Load("ReadexPro-Regular"),
        ["ReadexPro-Medium"] = Load("ReadexPro-Medium"),
        ["ReadexPro-SemiBold"] = Load("ReadexPro-SemiBold"),
    });

    private static readonly ConcurrentDictionary<SKTypeface, SKShaper> Shapers = new();

    public static SKTypeface For(ShareWeight weight, bool arabic) => Faces.Value[(weight, arabic) switch
    {
        (ShareWeight.Medium, true) => "ReadexPro-Medium",
        (ShareWeight.SemiBold, true) => "ReadexPro-SemiBold",
        (_, true) => "ReadexPro-Regular",   // Geist Mono has no Arabic letters: Arabic in a chip uses Readex
        (ShareWeight.Medium, false) => "Geist-Medium",
        (ShareWeight.SemiBold, false) => "Geist-SemiBold",
        (ShareWeight.Mono, false) => "GeistMono-Regular",
        _ => "Geist-Regular"
    }];

    public static SKShaper ShaperFor(SKTypeface typeface) => Shapers.GetOrAdd(typeface, t => new SKShaper(t));

    private static SKTypeface Load(string name)
    {
        using var stream = typeof(ShareFonts).Assembly.GetManifestResourceStream($"Madarik.ShareFonts.{name}.ttf")
            ?? throw new InvalidOperationException($"The embedded font {name}.ttf is missing.");
        using var data = SKData.Create(stream);
        return SKTypeface.FromData(data) ?? throw new InvalidOperationException($"The embedded font {name}.ttf could not be read.");
    }
}
