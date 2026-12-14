using Madarik.WebUI.Helpers;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>"Go back to the previous page" from the Referer: a Referer on the same Host whose path is "//evil.com" used to redirect off the site.</summary>
public sealed class SafeRefererTests
{
    private static HttpRequest Request(string referer)
    {
        var context = new DefaultHttpContext();
        context.Request.Host = new HostString("academy.test");
        context.Request.Headers.Referer = referer;
        return context.Request;
    }

    [Theory]
    [InlineData("https://academy.test/courses?q=1", "/courses?q=1")]
    [InlineData("https://academy.test//evil.com/x", null)]
    [InlineData("https://academy.test/\\evil.com/x", null)]
    [InlineData("https://other.example/courses", null)]
    [InlineData("not a url", null)]
    public void OnlySameSiteLocalPathsComeBack(string referer, string? expected)
        => Assert.Equal(expected, SafeReferer.LocalPathOrNull(Request(referer)));
}
