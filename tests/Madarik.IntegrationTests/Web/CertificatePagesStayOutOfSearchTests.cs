using System.Net;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// A certificate page shows the holder's full name in two languages: a shared link found by a search engine indexed a
/// named person. The page and the PDF carry X-Robots-Tag noindex (the page also the meta tag); the empty form stays
/// indexable.
/// </summary>
public sealed class CertificatePagesStayOutOfSearchTests(TestSite site) : IClassFixture<TestSite>
{
    private const string RobotsMeta = "<meta name=\"robots\" content=\"noindex, nofollow\"";

    [Theory]
    [InlineData("/verify/MDK-SOME-CODE")]
    [InlineData("/verify/MDK-SOME-CODE?culture=ar")]
    [InlineData("/verify/MDK-SOME-CODE/pdf")]
    public async Task ACertificateAddress_IsNoindex(string url)
    {
        using var client = site.Visitor();

        var response = await client.GetAsync(url);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal("noindex, nofollow", string.Join(",", response.Headers.GetValues("X-Robots-Tag")));
        Assert.Contains(RobotsMeta, html, StringComparison.Ordinal);
        // The canonical pointed at the lower-cased code URL: a second, contradictory signal on a page kept out of search.
        Assert.DoesNotContain("rel=\"canonical\"", html, StringComparison.Ordinal);
    }

    /// <summary>An unknown code answered 200, so link checkers and crawlers kept it as a real page: now 404 with the same friendly page.</summary>
    [Theory]
    [InlineData("/verify/MDK-NONE-0000")]
    [InlineData("/verify/MDK-NONE-0000/pdf")]
    public async Task AnUnknownCode_Answers404_WithTheFriendlyPage(string url)
    {
        using var client = site.Visitor().InEnglish();

        var response = await client.GetAsync(url);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains(En["VerifyCertificateVerify_NoCredentialMatchesThisID"], html, StringComparison.Ordinal);
        Assert.Contains(RobotsMeta, html, StringComparison.Ordinal);
    }

    private static readonly Dictionary<string, string> En =
        RepoPaths.LoadResx("SharedResource.en.resx").GroupBy(e => e.Key).ToDictionary(g => g.Key, g => g.First().Value);

    /// <summary>
    /// A crawler only sees the noindex when it may fetch the page: a robots.txt Disallow would leave an already shared
    /// link in the index, without its snippet but with the holder's name in the URL's anchor text.
    /// </summary>
    [Fact]
    public async Task RobotsTxt_LetsCrawlersReadTheNoindex()
    {
        using var client = site.Visitor();

        var robots = await client.GetStringAsync("/robots.txt");

        Assert.DoesNotContain("Disallow: /verify", robots, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TheEmptyVerifyForm_StaysIndexable()
    {
        using var client = site.Visitor();

        var response = await client.GetAsync("/verify");
        var html = await response.Content.ReadAsStringAsync();

        Assert.False(response.Headers.Contains("X-Robots-Tag"));
        Assert.DoesNotContain(RobotsMeta, html, StringComparison.Ordinal);
    }
}
