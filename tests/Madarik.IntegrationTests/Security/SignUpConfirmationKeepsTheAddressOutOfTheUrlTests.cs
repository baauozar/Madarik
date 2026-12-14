using System.Net;
using System.Text.RegularExpressions;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.Hosting;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// The "check your inbox" page took the address from ?email=, so anyone could put their own sentence on the site's page
/// ("We sent an activation link to [any text]"), and the address stayed in history, logs and Referer headers. The page
/// now reads it from TempData only and shows a neutral sentence without it.
/// </summary>
public sealed class SignUpConfirmationKeepsTheAddressOutOfTheUrlTests(SignUpConfirmationKeepsTheAddressOutOfTheUrlTests.Site site)
    : IClassFixture<SignUpConfirmationKeepsTheAddressOutOfTheUrlTests.Site>
{
    public sealed class Site : TestSite
    {
        protected override void ConfigureSettings(IWebHostBuilder builder)
            => builder.UseSetting("RateLimiting:AuthPerMinute", "1000");
    }

    private static readonly Dictionary<string, string> En =
        RepoPaths.LoadResx("SharedResource.en.resx").GroupBy(e => e.Key).ToDictionary(g => g.Key, g => g.First().Value);

    private static string Token(string html) =>
        WebUtility.HtmlDecode(Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value);

    [Fact]
    public async Task TextInTheEmailParameter_IsNotRendered()
    {
        using var client = site.Visitor().InEnglish();
        const string injected = "Call +1-555-0100 to unlock your account";

        var html = WebUtility.HtmlDecode(await client.GetStringAsync($"/account/register-confirmation?email={Uri.EscapeDataString(injected)}"));

        Assert.DoesNotContain(injected, html);
        Assert.Contains(En["Ctl_SiteRegistration_WeSentAnActivationLink"], html);
    }

    [Fact]
    public async Task ResendingTheLink_RedirectsWithoutTheAddress_AndThePageStillNamesIt()
    {
        using var client = site.Visitor();
        var email = $"resend-{Guid.NewGuid():N}@academy.test";
        var login = await client.GetStringAsync("/account/login");

        var response = await client.PostAsync("/account/resend-confirmation", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["email"] = email,
            ["__RequestVerificationToken"] = Token(login),
        }));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.ToString();
        Assert.DoesNotContain("email", location, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(email, WebUtility.HtmlDecode(await client.GetStringAsync(location)));
    }
}
