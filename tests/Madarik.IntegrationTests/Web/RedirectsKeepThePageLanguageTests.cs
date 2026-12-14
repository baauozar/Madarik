using Madarik.WebUI.Filters;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// An own-site redirect answered to a page opened with ?culture= carries the culture on; another site, the language
/// switch and a URL that already names a culture are left alone.
/// </summary>
public sealed class RedirectsKeepThePageLanguageTests
{
    [Theory]
    [InlineData("/student", "/student?culture=ar")]
    [InlineData("/courses?x=1", "/courses?x=1&culture=ar")]
    [InlineData("/a#b", "/a?culture=ar#b")]
    [InlineData("~/student", "/student?culture=ar")]
    public void AnOwnSitePath_GetsTheCulture(string url, string expected)
        => Assert.Equal(expected, RedirectsKeepTheQueryCultureFilter.WithCulture(url, "ar"));

    [Theory]
    [InlineData("//evil.test/x")]
    [InlineData("/\\evil.test/x")]
    [InlineData("https://evil.test/x")]
    [InlineData("/culture/en?returnUrl=%2F")]
    [InlineData("/courses?culture=en")]
    [InlineData("/courses?x=1&culture=en")]
    public void OtherSitesAndCultureLinks_AreLeftAlone(string url)
        => Assert.Null(RedirectsKeepTheQueryCultureFilter.WithCulture(url, "ar"));
}
