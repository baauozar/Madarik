using System.Text.RegularExpressions;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Conventions;

/// <summary>
/// Rules that only the style sheets and the bell view can keep: Arabic words (a month name, the server pill) never use the
/// mono face, English text fields in an Arabic form start at the left, a link target is at least 24px, and the bell's
/// accessible name carries the digit the badge shows (WCAG 2.5.3).
/// </summary>
public sealed class ArabicWordsAndSmallControlsStyleRulesTests
{
    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([RepoPaths.WebUi(), .. parts]));

    [Fact]
    public void TableNumberCellsAndTheTelemetryPill_AreSetInTheBodyFace_OnArabicPages()
    {
        var tables = Read("Styles", "dashboard", "tables.css");
        Assert.Matches(@":root\[lang=""ar""\]\s+\.table td\.is-num\s*\{\s*font-family:\s*var\(--font-sans\)", tables.Replace(",\n", " "));

        var shell = Read("Styles", "shells", "app-shell.css");
        Assert.Matches(@":root\[lang=""ar""\]\s+\.telemetry\s*\{[^}]*font-family:\s*var\(--font-sans\)", shell);
    }

    [Fact]
    public void ArabicFormsAlignOnlyNonProseLtrInputsToTheRight()
    {
        var account = Read("Styles", "pages", "account.css");
        // The old blanket rule right-aligned English names, titles and bios on Arabic pages.
        Assert.DoesNotMatch(@":root\[dir=""rtl""\]\s+\.input\[dir=""ltr""\]\s*\{", account);
        Assert.Contains(":is([type=\"email\"], [type=\"password\"], [type=\"url\"], [type=\"tel\"], .input--mono)", account, StringComparison.Ordinal);
    }

    [Fact]
    public void EditorFooter_UsesTheBodyFace_AndKeepsTheCounterOnOneLine()
    {
        var css = Read("Styles", "dashboard", "editor.css");
        var foot = Regex.Match(css, @"\.editor__foot\s*\{[^}]*\}").Value;
        Assert.DoesNotContain("--font-mono", foot, StringComparison.Ordinal);
        Assert.Matches(@"\.editor__foot > :last-child\s*\{[^}]*white-space:\s*nowrap", css);
        Assert.Contains("run.dir = \"ltr\"", Read("Scripts", "editor.js"), StringComparison.Ordinal);   // the Markdown examples
    }

    [Fact]
    public void LinkArrow_IsAtLeast24PixelsTall()
        => Assert.Matches(@"\.link-arrow\s*\{[^}]*min-block-size:\s*1\.5rem", Read("Styles", "pages", "home.css"));

    [Fact]
    public void TheBellsAccessibleName_ContainsTheBadgeText_InBothLanguages()
    {
        foreach (var language in new[] { "en", "ar" })
        {
            var resx = Read("Resources", $"SharedResource.{language}.resx");
            Assert.Matches(@"name=""Inbox_BellAria""[^>]*><value>[^<]*\{0\}[^<]*</value>", resx);
        }
        var view = Read("Views", "Shared", "Components", "NoticeBell", "Default.cshtml");
        Assert.Contains("string.Format(L[\"Inbox_BellAria\"].Value, shown)", view, StringComparison.Ordinal);
        Assert.Contains("<bdi dir=\"ltr\">@shown</bdi>", view, StringComparison.Ordinal);
    }
}
