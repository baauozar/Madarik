using System.Globalization;
using System.Text.RegularExpressions;
using Madarik.WebUI.Formatting;
using Xunit;

namespace Madarik.IntegrationTests.Localization;

/// <summary>
/// BidiText matches stored user text with a 100 ms timeout. When a match times out the text must still come out encoded,
/// never raw and never half isolated. The production patterns cannot be made to time out cheaply, so the internal
/// overloads take the patterns and the tests pass a catastrophic one with a 1 ms timeout.
/// </summary>
public sealed class BidiTextFallsBackToEncodedTextTests
{
    private static readonly string Pathological = new string('a', 48) + "!";

    private static Regex Catastrophic() => new("(a+)+$", RegexOptions.None, TimeSpan.FromMilliseconds(1));

    private static void InArabic(Action body)
    {
        var (ui, cur) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = new CultureInfo("ar");
        try { body(); }
        finally { (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (ui, cur); }
    }

    [Fact]
    public void ATimeoutWhileIsolatingPlainText_ReturnsTheEncodedTextWithoutIsolation()
        => InArabic(() =>
        {
            var html = BidiText.IsolatedHtml("<b>" + Pathological + "</b>", always: true, Catastrophic());

            Assert.StartsWith("&lt;b&gt;aaaa", html, StringComparison.Ordinal);
            Assert.DoesNotContain("<", html, StringComparison.Ordinal);
            Assert.DoesNotContain("<bdi", html, StringComparison.Ordinal);
        });

    [Fact]
    public void ATimeoutWhileIsolatingHtml_ReturnsTheHtmlUnchangedWithoutIsolation()
        => InArabic(() =>
        {
            var input = "<p>" + Pathological + "</p>";

            var html = BidiText.IsolateInHtml(input, Catastrophic(), Catastrophic());

            Assert.Equal(input, html);
            Assert.DoesNotContain("<bdi", html, StringComparison.Ordinal);
        });

    [Fact]
    public void FormatDate_UnderTheArabicCulture_UsesWesternDigits()
        => InArabic(() =>
            Assert.Matches(@"^[1-9] \S+ 2026$", CultureFormatter.FormatDate(new DateTime(2026, 12, 9, 0, 0, 0, DateTimeKind.Utc))));
}
