using System.Net;
using System.Text.RegularExpressions;
using Madarik.Domain.Constants;
using Madarik.Infrastructure.Identity;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// Audit item 12: Arabic is the bare address and English the address with ?culture=en, so the language switch sends the
/// visitor to the page's address in the chosen language (any culture already in returnUrl goes), still writes the
/// language cookie, and still saves a signed-in user's email language on a POST only.
/// </summary>
public sealed class TheLanguageSwitchLeadsToTheAddressOfTheLanguageTests(SignedInSite site) : IClassFixture<SignedInSite>
{
    private static string? CultureCookie(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var cookies)
            ? cookies.LastOrDefault(c => c.StartsWith(EnglishPages.CookieName + "=", StringComparison.Ordinal))
            : null;

    [Theory]
    [InlineData("en", "/", "/?culture=en")]
    [InlineData("en", "/x", "/x?culture=en")]
    [InlineData("en", "/courses?page=2", "/courses?page=2&culture=en")]
    [InlineData("en", "/courses?culture=ar&page=2", "/courses?page=2&culture=en")]
    [InlineData("en", "/contact#form", "/contact?culture=en#form")]
    [InlineData("ar", "/x?culture=en", "/x")]
    [InlineData("ar", "/courses?page=2&culture=en", "/courses?page=2")]
    [InlineData("ar", "/courses?CULTURE=en&page=2", "/courses?page=2")]
    [InlineData("ar", "/x", "/x")]
    [InlineData("en", "https://elsewhere.example/", "/?culture=en")]   // not a local address: the home page
    [InlineData("ar", "//elsewhere.example/", "/")]
    public async Task TheSwitch_RedirectsToTheAddressOfTheChosenLanguage_AndWritesTheCookie(string culture, string returnUrl, string location)
    {
        using var client = site.Visitor();

        var response = await client.GetAsync($"/culture/setculture?culture={culture}&returnUrl={Uri.EscapeDataString(returnUrl)}");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(location, response.Headers.Location?.OriginalString);
        Assert.Contains($"c%3D{culture}", CultureCookie(response) ?? "no culture cookie", StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASignedInPost_SavesTheEmailLanguage_AndAGetDoesNot()
    {
        var userId = await site.CreateUserAsync(twoFactor: false);
        using var browser = site.Browser(userId, AppRoles.Student);

        var get = await browser.GetAsync("/culture/setculture?culture=ar&returnUrl=%2Fstudent%2Fdashboard");
        Assert.Equal(HttpStatusCode.Redirect, get.StatusCode);
        Assert.Null(await PreferredLanguageAsync(userId));

        var dashboard = await browser.GetStringAsync("/student/dashboard");
        var post = await browser.PostAsync("/culture/setculture", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(dashboard),
            ["culture"] = "en",
            ["returnUrl"] = "/student/dashboard"
        }));

        Assert.Equal(HttpStatusCode.Redirect, post.StatusCode);
        Assert.Equal("/student/dashboard?culture=en", post.Headers.Location?.OriginalString);
        Assert.Equal("en", await PreferredLanguageAsync(userId));
    }

    [Fact]
    public async Task TheDashboardSwitch_OnAnEnglishUrlPage_DropsTheCultureAndKeepsTheRestOfTheQuery()
    {
        var userId = await site.CreateUserAsync(twoFactor: false);
        using var browser = site.Browser(userId, AppRoles.Student);

        var html = await browser.GetStringAsync("/student/dashboard?CULTURE=en&tab=all");

        Assert.Contains("name=\"culture\" value=\"ar\"", html, StringComparison.Ordinal);
        Assert.Contains("name=\"returnUrl\" value=\"/student/dashboard?tab=all\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARefusedForm_SwitchesBackToThePageItWasSentFrom_WithoutItsCulture()
    {
        using var admin = site.Browser(await site.CreateUserAsync(), AppRoles.Admin);
        var page = await admin.GetStringAsync("/admin/Instructors/Index");

        using var post = new HttpRequestMessage(HttpMethod.Post, "/admin/Instructors/Create");
        post.Headers.Referrer = new Uri(admin.BaseAddress!, "/admin/Instructors/Index?CULTURE=en&tab=all");
        post.Content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(page),
            ["FullNameEn"] = "",   // refused: the dialog is re-rendered by the POST
        });
        var response = await admin.SendAsync(post);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("name=\"returnUrl\" value=\"/admin/Instructors/Index?tab=all\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThePublicSwitch_NeverCarriesTheCulture_AndKeepsOnlyTheCachedQueryKeys()
    {
        using var client = site.Visitor();

        var html = WebUtility.HtmlDecode(await client.GetStringAsync("/courses?CULTURE=en&q=web&tab=all"));

        var href = Regex.Match(html, "href=\"(/culture/setculture\\?[^\"]+)\"").Groups[1].Value;
        var query = QueryHelpers.ParseQuery(new Uri(new Uri("https://x"), href).Query);
        Assert.Equal("ar", query["culture"].ToString());
        Assert.Equal("/courses?q=web", query["returnUrl"].ToString());
    }

    private async Task<string?> PreferredLanguageAsync(string userId)
    {
        using var scope = site.Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByIdAsync(userId))?.PreferredLanguage;
    }
}
