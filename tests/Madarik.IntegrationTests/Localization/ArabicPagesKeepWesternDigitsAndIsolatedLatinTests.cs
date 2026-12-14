using System.Globalization;
using Madarik.WebUI.Formatting;
using Madarik.WebUI.TagHelpers;
using Xunit;

namespace Madarik.IntegrationTests.Localization;

/// <summary>
/// The course page printed «دوت نت ١٠» (a row saved before digits were normalised), «وإطار EF Core 10،» broke so that
/// «10،» started its own line, and every «د.» instructor was drawn with the initial «د».
/// </summary>
public sealed class ArabicPagesKeepWesternDigitsAndIsolatedLatinTests
{
    private static T InCulture<T>(string culture, Func<T> read)
    {
        var (ui, cur) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = new CultureInfo(culture);
        try { return read(); }
        finally { (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (ui, cur); }
    }

    [Theory]
    [InlineData("ar", "معمارية الأنظمة في دوت نت ١٠", "معمارية الأنظمة في دوت نت 10")]
    [InlineData("ar", "خبرة ۱۵ عاماً", "خبرة 15 عاماً")]
    public void BilingualText_ReachesThePageWithWesternDigits(string culture, string arabic, string expected)
    {
        var shown = InCulture(culture, () => CultureFormatter.Pick(culture == "en" ? "" : "English", arabic));
        Assert.Equal(culture == "en" ? arabic : expected, shown);
    }

    [Fact]
    public void ADotBeforeALatinWord_StaysOnTheWordOnArabicPages()
    {
        var arabic = InCulture("ar", () => CultureFormatter.Pick("Enterprise .NET 10", "معمارية الأنظمة في .NET 10"));
        var english = InCulture("en", () => CultureFormatter.Pick("Enterprise .NET 10", "معمارية الأنظمة في .NET 10"));

        Assert.Equal("معمارية الأنظمة في ‎.NET 10", arabic);
        Assert.Equal("Enterprise .NET 10", english);
        Assert.Equal("نهاية الجملة. ثم", InCulture("ar", () => CultureFormatter.Pick("", "نهاية الجملة. ثم")));
    }

    [Fact]
    public void LatinRunsInArabicText_SitInTheirOwnBdi()
    {
        var html = InCulture("ar", () => BidiText.Isolate("بناء الأنظمة باستخدام إطار EF Core 10، وأنماط .NET 10 & SQL").ToString());

        Assert.Contains("<bdi dir=\"ltr\" class=\"latin\">EF Core 10</bdi>،", html);
        Assert.Contains("<bdi dir=\"ltr\" class=\"latin\">.NET 10</bdi>", html);
        Assert.Contains("&amp;", html);               // encoded once, never split into a <bdi>
        Assert.DoesNotContain(">amp</bdi>", html);
    }

    [Fact]
    public void EnglishPages_GetTheTextEncodedAndUnchanged()
        => Assert.Equal("EF Core &amp; .NET", InCulture("en", () => BidiText.Isolate("EF Core & .NET").ToString()));

    [Theory]
    [InlineData("ar", "John <Smith>", "<bdi><bdi dir=\"ltr\" class=\"latin\">John</bdi> &lt;<bdi dir=\"ltr\" class=\"latin\">Smith</bdi>&gt;</bdi>")]
    [InlineData("en", "عبد الله & co", "<bdi>عبد الله &amp; co</bdi>")]
    [InlineData("en", "</bdi><script>x</script>", "<bdi>&lt;/bdi&gt;&lt;script&gt;x&lt;/script&gt;</bdi>")]
    [InlineData("ar", "</bdi><script>x</script>", "<bdi>&lt;/<bdi dir=\"ltr\" class=\"latin\">bdi</bdi>&gt;&lt;<bdi dir=\"ltr\" class=\"latin\">script</bdi>&gt;<bdi dir=\"ltr\" class=\"latin\">x</bdi>&lt;/<bdi dir=\"ltr\" class=\"latin\">script</bdi>&gt;</bdi>")]
    [InlineData("ar", "\u202Eabc", "<bdi>\u202E<bdi dir=\"ltr\" class=\"latin\">abc</bdi></bdi>")]
    [InlineData("en", "\u202Eabc", "<bdi>\u202Eabc</bdi>")]
    public void ANameInsideASentence_IsIsolatedOnEveryPage(string culture, string name, string expected)
        => Assert.Equal(expected, InCulture(culture, () => BidiText.Name(name).ToString()));

    // Not a row of the theory above: xUnit serializes theory data as UTF-8, which would turn the lone surrogate into U+FFFD first.
    [Theory]
    [InlineData("ar")]
    [InlineData("en")]
    public void ANameWithALoneSurrogate_ComesOutAsTheReplacementCharacter(string culture)
    {
        var html = InCulture(culture, () => BidiText.Name("\uD800x").ToString()) ?? string.Empty;

        Assert.DoesNotContain(html, char.IsSurrogate);
        Assert.StartsWith("<bdi>\uFFFD", html, StringComparison.Ordinal);
    }

    /// <summary>
    /// IHtmlLocalizer writes an IHtmlContent argument as it is: BidiText.Name must hand it text encoded once, so
    /// "&lt;b&gt;&amp;" never turns into markup or into a double-encoded "&amp;amp;".
    /// </summary>
    [Fact]
    public void ANameInsideASentence_IsEncodedOnce_ThroughTheHtmlLocalizer()
    {
        var factory = new Microsoft.Extensions.Localization.ResourceManagerStringLocalizerFactory(
            Microsoft.Extensions.Options.Options.Create(new Microsoft.Extensions.Localization.LocalizationOptions { ResourcesPath = "Resources" }),
            Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        var h = new Microsoft.AspNetCore.Mvc.Localization.HtmlLocalizer<Madarik.WebUI.SharedResource>(
            new Microsoft.AspNetCore.Mvc.Localization.HtmlLocalizerFactory(factory));

        var written = InCulture("en", () =>
        {
            using var writer = new StringWriter();
            h["Dx_EditNamed", BidiText.Name("<b>&")].WriteTo(writer, System.Text.Encodings.Web.HtmlEncoder.Default);
            return writer.ToString();
        });

        Assert.Equal("Edit <bdi>&lt;b&gt;&amp;</bdi>", written);
    }

    [Theory]
    [InlineData("د. طارق المنصور", "ط")]
    [InlineData("أ.د. ليلى حداد", "ل")]
    [InlineData("Dr. Laila Haddad", "L")]
    [InlineData("Eng. Omar Al-Farsi", "O")]
    [InlineData("Dr.", "D")]
    [InlineData("سارة", "س")]
    public void AvatarInitial_SkipsALeadingTitle(string name, string initial)
        => Assert.Equal(initial, InCulture("en", () => AvatarTagHelper.InitialOf(name)));

    /// <summary>
    /// Isolate returns HTML that views print raw, so the only markup in it may be its own &lt;bdi&gt; wrappers: a script
    /// tag and quotes in the text come out encoded on Arabic pages (pieces around the Latin runs) and English pages.
    /// </summary>
    [Theory]
    [InlineData("ar")]
    [InlineData("en")]
    public void Isolate_EncodesTagsAndQuotes_InBothLanguages(string culture)
    {
        const string text = "نص <script>alert(\"x\")</script> it's \"quoted\" & done";

        var html = InCulture(culture, () => BidiText.Isolate(text).ToString() ?? string.Empty);

        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;", html, StringComparison.Ordinal);
        Assert.Contains("&quot;", html, StringComparison.Ordinal);
        Assert.Contains("&#39;", html, StringComparison.Ordinal);
        var withoutWrappers = html
            .Replace("<bdi dir=\"ltr\" class=\"latin latin--long\">", "", StringComparison.Ordinal)
            .Replace("<bdi dir=\"ltr\" class=\"latin\">", "", StringComparison.Ordinal)
            .Replace("</bdi>", "", StringComparison.Ordinal);
        Assert.DoesNotContain(withoutWrappers, c => c is '<' or '>' or '"' or '\'');
        Assert.Equal(text, System.Net.WebUtility.HtmlDecode(withoutWrappers));
    }

    /// <summary>A run of up to 28 characters stays on one line; the 29th turns it into a wrapping run (it must not widen the page).</summary>
    [Theory]
    [InlineData(28, "latin")]
    [InlineData(29, "latin latin--long")]
    public void LatinRuns_WrapOnlyAboveTheNamedLength(int length, string expectedClass)
    {
        Assert.Equal(28, BidiText.LongRunLength);
        var run = new string('a', length);
        var html = InCulture("ar", () => BidiText.Isolate($"نص {run} نص").ToString());
        Assert.Contains($"<bdi dir=\"ltr\" class=\"{expectedClass}\">{run}</bdi>", html, StringComparison.Ordinal);
    }
}
