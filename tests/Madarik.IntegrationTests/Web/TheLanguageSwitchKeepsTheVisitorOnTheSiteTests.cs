using System.Net;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// Security review of audit item 12 (SEC-03): return URLs a browser could read as another site (a backslash, an encoded
/// or raw tab, ~//, a fragment that looks like a path) or that try to split the header (CR LF) always lead to a path on
/// this site. Browsers drop tab, CR and LF from a URL before they parse it, so "/\t/evil" would be "//evil": the Location
/// carries none of them and still starts with one plain slash after they are removed.
/// Its own site: the anonymous "forms" limit (12 a minute) would not cover these rows on top of the switch tests in TheLanguageSwitchParsesTheReturnQueryTests.
/// </summary>
public sealed class TheLanguageSwitchKeepsTheVisitorOnTheSiteTests(TestSite site) : IClassFixture<TestSite>
{
    [Theory]
    [InlineData("en", "/\\evil.example", "/?culture=en")]
    [InlineData("ar", "/%5Cevil.example", "/%5Cevil.example")]
    [InlineData("en", "~//evil.example", "/?culture=en")]
    [InlineData("ar", "/%09/evil.example", "/%09/evil.example")]
    [InlineData("en", "/\t/evil.example", "/?culture=en")]
    [InlineData("en", "/x%0D%0ASet-Cookie:a=b", "/x%0D%0ASet-Cookie:a=b?culture=en")]
    [InlineData("en", "/#?//evil.example", "/?culture=en#?//evil.example")]
    [InlineData("en", "/x?a=%0D%0A&culture=ar", "/x?a=%0D%0A&culture=en")]
    public async Task TheSwitch_NeverRedirectsOffSite_ForAnyReturnUrlShape(string culture, string returnUrl, string expected)
    {
        using var client = site.Visitor();

        var response = await client.GetAsync($"/culture/setculture?culture={culture}&returnUrl={Uri.EscapeDataString(returnUrl)}");
        var location = response.Headers.Location?.OriginalString ?? "";
        var asBrowsersParseIt = location.Replace("\t", "", StringComparison.Ordinal)
            .Replace("\r", "", StringComparison.Ordinal).Replace("\n", "", StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(expected, location);
        Assert.DoesNotContain('\t', location);
        Assert.DoesNotContain('\r', location);
        Assert.DoesNotContain('\n', location);
        Assert.StartsWith("/", asBrowsersParseIt, StringComparison.Ordinal);
        Assert.False(asBrowsersParseIt.StartsWith("//", StringComparison.Ordinal) || asBrowsersParseIt.StartsWith("/\\", StringComparison.Ordinal), location);
    }
}
