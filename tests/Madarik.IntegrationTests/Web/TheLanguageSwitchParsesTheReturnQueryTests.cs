using System.Net;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// Review of audit item 12: the switch split the return URL's query by hand, so a culture under an encoded key
/// (cultur%65=ar, which the server reads as culture) stayed in the address of the other language. The query is parsed.
/// </summary>
public sealed class TheLanguageSwitchParsesTheReturnQueryTests(TestSite site) : IClassFixture<TestSite>
{
    [Theory]
    [InlineData("en", "/courses?cultur%65=ar&page=2", "/courses?page=2&culture=en")]
    [InlineData("ar", "/courses?cultur%65=en&page=2", "/courses?page=2")]
    [InlineData("ar", "/courses?%63ulture=en", "/courses")]
    [InlineData("en", "/courses?q=a%26b#list", "/courses?q=a%26b&culture=en#list")]   // an encoded & stays one value
    public async Task AnEncodedCultureKey_InTheReturnUrl_IsDropped(string culture, string returnUrl, string location)
    {
        using var client = site.Visitor();

        var response = await client.GetAsync($"/culture/setculture?culture={culture}&returnUrl={Uri.EscapeDataString(returnUrl)}");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(location, response.Headers.Location?.OriginalString);
    }
}
