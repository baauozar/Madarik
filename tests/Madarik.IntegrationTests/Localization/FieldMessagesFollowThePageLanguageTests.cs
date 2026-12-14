using System.Text.RegularExpressions;
using Madarik.Domain.Constants;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Localization;

/// <summary>
/// forms.js had page-language messages only for required, email, pattern and minimum length; a number or date field out of
/// range, or letters in a number field, showed the browser's language. Both layouts now render the fallbacks (node tests in
/// Scripts/tests/form-messages.test.mjs). The show-password button keeps one name and uses aria-pressed for its state.
/// </summary>
public sealed class FieldMessagesFollowThePageLanguageTests(SignedInSite site) : IClassFixture<SignedInSite>
{
    private const string EnglishRangeMin = "The lowest allowed value is {0}.";
    private const string ArabicRangeMin = "أقل قيمة مسموحة: {0}.";

    [Theory]
    [InlineData("/account/login?culture=en", EnglishRangeMin)]
    [InlineData("/account/login", ArabicRangeMin)]
    [InlineData("/account/login?culture=ar", ArabicRangeMin)]
    public async Task EveryPage_CarriesTheFallbackMessages(string url, string rangeMin)
    {
        var html = System.Net.WebUtility.HtmlDecode(await site.CreateClient().GetStringAsync(url));
        Assert.Contains("id=\"validationStrings\"", html, StringComparison.Ordinal);
        Assert.Contains(rangeMin, html, StringComparison.Ordinal);
        Assert.Contains("data-url=\"", html, StringComparison.Ordinal);
        // forms.js picks data-msg-url or data-msg-email by the field's type (a bad link used to ask for an email).
        Assert.Matches("type=\"email\"[^>]*data-msg-email=\"[^\"]+\"[^>]*data-msg-url=\"[^\"]+\"", html);
    }

    /// <summary>The public layout (sign-in page) and the dashboard layout both render the fallbacks in the page language.</summary>
    [Theory]
    [InlineData("ar", ArabicRangeMin)]
    [InlineData("en", EnglishRangeMin)]
    public async Task BothLayouts_RenderTheFallbacks(string culture, string rangeMin)
    {
        using var student = site.Browser(await site.CreateUserAsync(), AppRoles.Student);
        var publicPage = System.Net.WebUtility.HtmlDecode(await site.CreateClient().GetStringAsync($"/account/login?culture={culture}"));
        var dashboard = System.Net.WebUtility.HtmlDecode(await student.GetStringAsync($"/student/dashboard?culture={culture}"));

        Assert.Contains("id=\"sidebar\"", dashboard, StringComparison.Ordinal);   // really the dashboard layout
        foreach (var html in new[] { publicPage, dashboard })
        {
            var strings = Regex.Match(html, "<[^>]*id=\"validationStrings\"[^>]*>");
            Assert.True(strings.Success, "no validation strings element");
            Assert.Contains(rangeMin, strings.Value, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ThePasswordToggle_KeepsOneName_AndSaysItsStateWithAriaPressed()
    {
        var html = await site.CreateClient().GetStringAsync("/account/login");

        var toggles = Regex.Matches(html, "<button[^>]*data-reveal-toggle[^>]*>").Select(m => m.Value).ToList();
        Assert.NotEmpty(toggles);
        Assert.All(toggles, toggle =>
        {
            Assert.Contains("aria-pressed=\"false\"", toggle, StringComparison.Ordinal);
            Assert.Single(Regex.Matches(toggle, "aria-label=\""));
            Assert.DoesNotContain("data-label-hide", toggle, StringComparison.Ordinal);
        });
    }

    /// <summary>
    /// An invariant over every script: whichever file handles the show-password button changes aria-pressed, never the
    /// button's name.
    /// </summary>
    [Fact]
    public void ThePasswordToggleScript_NeverRenamesTheButton()
    {
        var toggleScripts = Directory.EnumerateFiles(RepoPaths.WebUi("Scripts"), "*.js", SearchOption.AllDirectories)
            .Select(File.ReadAllText)
            .Where(js => js.Contains("data-reveal-toggle", StringComparison.Ordinal))
            .ToList();

        Assert.NotEmpty(toggleScripts);
        Assert.All(toggleScripts, js =>
        {
            Assert.Contains("aria-pressed", js, StringComparison.Ordinal);
            Assert.DoesNotContain("setAttribute(\"aria-label\"", js, StringComparison.Ordinal);
        });
    }
}
