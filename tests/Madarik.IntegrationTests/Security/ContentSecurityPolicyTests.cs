using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// Scripts come only as files from the site. The header used to carry a per-request nonce that no page used: it only
/// widened the policy for an injected &lt;script nonce=...&gt;. No inline script, no eval, no outside origin.
/// </summary>
public sealed class ContentSecurityPolicyTests(TestSite site) : IClassFixture<TestSite>
{
    [Fact]
    public async Task ScriptsAreFilesFromTheSiteOnly()
    {
        using var client = site.Visitor();
        var response = await client.GetAsync("/");
        var csp = string.Join(" ", response.Headers.GetValues("Content-Security-Policy"));

        Assert.Contains("script-src 'self';", csp, StringComparison.Ordinal);
        Assert.DoesNotContain("nonce-", csp, StringComparison.Ordinal);
        Assert.DoesNotContain("unsafe-eval", csp, StringComparison.Ordinal);
        Assert.DoesNotContain("'unsafe-inline'; ", csp.Replace("style-src-attr 'unsafe-inline'; ", "", StringComparison.Ordinal), StringComparison.Ordinal);
    }
}
