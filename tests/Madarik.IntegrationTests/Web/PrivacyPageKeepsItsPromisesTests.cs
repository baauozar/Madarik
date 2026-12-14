using Madarik.Domain.Entities;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Helpers;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>The cookie and email retention lines on the Privacy page use the same numbers as the code .</summary>
public sealed class PrivacyPageKeepsItsPromisesTests(SignedInSite site) : IClassFixture<SignedInSite>
{
    [Fact]
    public async Task Privacy_NamesTheDeviceCookieAndTheOfficialReplyRetentionWithTheCodesNumbers()
    {
        using var english = site.Visitor().InEnglish();

        var page = System.Net.WebUtility.HtmlDecode(await english.GetStringAsync("/privacy"));

        Assert.Contains($"remembers for {KnownDeviceCookie.Lifetime.Days} days that this browser has signed in", page, StringComparison.Ordinal);
        // The page says whole years; the number of years comes from the code's retention, so changing it fails this test.
        Assert.Equal(0, OfficialEmail.RetentionDays % 365);
        var years = OfficialEmail.RetentionDays / 365;
        var unit = years == 1 ? "year" : "years";
        Assert.Contains($"Replies an admin sends to your contact messages: {years} {unit}.", page, StringComparison.Ordinal);
    }
}
