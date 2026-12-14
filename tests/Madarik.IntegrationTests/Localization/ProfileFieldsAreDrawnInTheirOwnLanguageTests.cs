using System.Globalization;
using Madarik.WebUI.Formatting;
using Xunit;

namespace Madarik.IntegrationTests.Localization;

/// <summary>
/// The admin's profile review shows the English and the Arabic fields side by side on a page of either language: each
/// field is drawn in its own direction, and the text a user typed is always encoded.
/// </summary>
public sealed class ProfileFieldsAreDrawnInTheirOwnLanguageTests
{
    private static string InCulture(string culture, Func<string?> read)
    {
        var (ui, cur) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = new CultureInfo(culture);
        try { return read() ?? string.Empty; }
        finally { (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (ui, cur); }
    }

    [Theory]
    [InlineData("ar")]
    [InlineData("en")]
    public void EnglishField_IsOneLeftToRightRun_OnEveryPage(string culture)
        => Assert.Equal("<bdi dir=\"ltr\">Senior .NET engineer, C# &amp; EF Core 10.</bdi>",
            InCulture(culture, () => BidiText.IsolateEnglishField("Senior .NET engineer, C# & EF Core 10.").ToString()));

    [Theory]
    [InlineData("ar")]
    [InlineData("en")]
    public void EnglishField_ThatTriesToCloseTheIsolate_StaysText(string culture)
    {
        var html = InCulture(culture, () => BidiText.IsolateEnglishField("</bdi><script>alert(1)</script>").ToString());

        Assert.Equal("<bdi dir=\"ltr\">&lt;/bdi&gt;&lt;script&gt;alert(1)&lt;/script&gt;</bdi>", html);
    }

    [Theory]
    [InlineData("ar")]
    [InlineData("en")]
    public void ArabicField_IsolatesItsLatinRuns_OnEveryPage(string culture)
    {
        var html = InCulture(culture, () => BidiText.IsolateArabicField("مهندس .NET و C#").ToString());

        Assert.Equal("مهندس <bdi dir=\"ltr\" class=\"latin\">.NET</bdi> و <bdi dir=\"ltr\" class=\"latin\">C#</bdi>", html);
    }

    [Theory]
    [InlineData("ar")]
    [InlineData("en")]
    public void ArabicField_ThatTriesToCloseTheIsolate_StaysText(string culture)
    {
        var html = InCulture(culture, () => BidiText.IsolateArabicField("نص </bdi><script>x</script>").ToString());

        Assert.DoesNotContain("<script", html, StringComparison.Ordinal);
        Assert.DoesNotContain("</bdi><", html, StringComparison.Ordinal);
        Assert.Contains("&lt;/", html, StringComparison.Ordinal);
    }

    [Fact]
    public void EmptyFields_DrawNothing()
    {
        Assert.Equal(string.Empty, InCulture("ar", () => BidiText.IsolateEnglishField(null).ToString()));
        Assert.Equal(string.Empty, InCulture("ar", () => BidiText.IsolateEnglishField("").ToString()));
        Assert.Equal(string.Empty, InCulture("en", () => BidiText.IsolateArabicField(null).ToString()));
    }

    [Fact]
    public void ALongFieldOfMixedRuns_IsIsolatedAndEncodedWithinTheMatchTimeout()
    {
        // The patterns carry a 100 ms timeout; ordinary text, even very long, finishes well inside it.
        var text = string.Concat(Enumerable.Repeat("نص C# .NET 10 <b>&amp; ", 2_000));

        var html = InCulture("ar", () => BidiText.IsolateArabicField(text).ToString());

        Assert.DoesNotContain("<b>", html, StringComparison.Ordinal);
        Assert.Contains("<bdi dir=\"ltr\" class=\"latin\">C# .NET 10</bdi>", html, StringComparison.Ordinal);
    }
}
