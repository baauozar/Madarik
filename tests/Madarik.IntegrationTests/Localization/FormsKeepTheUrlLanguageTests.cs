using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Text.RegularExpressions;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Helpers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Localization;

/// <summary>
/// Arabic is the default language; the English canonical address is ?culture=en and a visitor who lands there has no
/// language cookie. Its forms hand the language on (CultureFormTagHelper), so a post answers in English, and the post
/// keeps it for the redirect after it (QueryCultureCookieFilter, only once antiforgery validation passed). The ?culture=ar
/// override works the same way. The whole site runs (Program.cs pipeline, environment "Testing", EF InMemory).
/// Also: no rendered form carries the framework's English validation text (LocalizedValidationMetadataProvider).
/// </summary>
public sealed partial class FormsKeepTheUrlLanguageTests(FormsKeepTheUrlLanguageTests.Site site)
    : IClassFixture<FormsKeepTheUrlLanguageTests.Site>
{
    private static readonly string CultureCookie = EnglishPages.CookieName;

    public sealed class Site : TestSite
    {
        protected override void ConfigureSettings(IWebHostBuilder builder)
        {
            builder.UseSetting("RateLimiting:AuthPerMinute", "1000");
            builder.UseSetting("RateLimiting:SearchPerMinute", "1000");
        }
    }

    private static Dictionary<string, string> Resx(string file) =>
        RepoPaths.LoadResx(file).GroupBy(e => e.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Value, StringComparer.Ordinal);

    private static bool SetsCultureCookie(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var cookies) && cookies.Any(c => c.StartsWith(CultureCookie + "=", StringComparison.Ordinal));

    private static string FormAction(string html, string path)
    {
        var match = Regex.Match(html, $"<form[^>]*action=\"({Regex.Escape(path)}[^\"]*)\"");
        Assert.True(match.Success, $"no form posting to {path}");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    private static string AntiforgeryToken(string html) =>
        WebUtility.HtmlDecode(Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value);

    [Fact]
    public async Task InvalidRegisterFormPostedFromTheEnglishPage_IsAnsweredInEnglish_AndKeepsEnglishForTheNextPage()
    {
        var ar = Resx("SharedResource.ar.resx");
        var en = Resx("SharedResource.en.resx");
        using var client = site.Visitor();

        var page = await client.GetAsync("/account/register?culture=en");
        var html = await page.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.False(SetsCultureCookie(page), "a GET never writes the language cookie for a visitor");

        var action = FormAction(html, "/account/register");
        Assert.Equal("/account/register?culture=en", action);

        var posted = await client.PostAsync(action, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = AntiforgeryToken(html),
            ["SelectedRole"] = "Student",
            ["FullName"] = "Sara Ali",
            ["Email"] = "sara@example.test",
            ["Password"] = "a-long-enough-password-1",
            ["ConfirmPassword"] = "a-different-password-22"
        }));
        var answer = WebUtility.HtmlDecode(await posted.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, posted.StatusCode);
        Assert.Contains("lang=\"en\"", answer, StringComparison.Ordinal);
        Assert.Contains(en["Val_PasswordsMatch"], answer, StringComparison.Ordinal);
        Assert.Contains(en["AccountRegister_AcceptTermsRequired"], answer, StringComparison.Ordinal);
        Assert.DoesNotContain(ar["AccountRegister_AcceptTermsRequired"], answer, StringComparison.Ordinal);
        // The re-rendered form still carries the language for the next try.
        Assert.Equal("/account/register?culture=en", FormAction(answer, "/account/register"));
        // The post keeps English for the redirect that follows a successful form.
        Assert.True(SetsCultureCookie(posted), "the post should keep the language the form was filled in");
    }

    /// <summary>The ?culture=ar override: the same hand-on, in Arabic.</summary>
    [Fact]
    public async Task InvalidRegisterFormPostedFromTheArabicOverride_IsAnsweredInArabic_AndKeepsArabicForTheNextPage()
    {
        var ar = Resx("SharedResource.ar.resx");
        var en = Resx("SharedResource.en.resx");
        using var client = site.Visitor();

        var page = await client.GetAsync("/account/register?culture=ar");
        var html = await page.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.False(SetsCultureCookie(page), "a GET never writes the language cookie for a visitor");

        var action = FormAction(html, "/account/register");
        Assert.Equal("/account/register?culture=ar", action);

        var posted = await client.PostAsync(action, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = AntiforgeryToken(html),
            ["SelectedRole"] = "Student",
            ["FullName"] = "سارة علي",
            ["Email"] = "sara@example.test",
            ["Password"] = "a-long-enough-password-1",
            ["ConfirmPassword"] = "a-different-password-22"
        }));
        var answer = WebUtility.HtmlDecode(await posted.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, posted.StatusCode);
        Assert.Contains("lang=\"ar\"", answer, StringComparison.Ordinal);
        Assert.Contains(ar["Val_PasswordsMatch"], answer, StringComparison.Ordinal);
        Assert.Contains(ar["AccountRegister_AcceptTermsRequired"], answer, StringComparison.Ordinal);
        Assert.DoesNotContain(en["AccountRegister_AcceptTermsRequired"], answer, StringComparison.Ordinal);
        // The re-rendered form still carries the language for the next try.
        Assert.Equal("/account/register?culture=ar", FormAction(answer, "/account/register"));
        // The post keeps Arabic for the redirect that follows a successful form.
        Assert.True(SetsCultureCookie(posted), "the post should keep the language the form was filled in");
    }

    [Fact]
    public async Task ACrossSitePostWithoutAValidToken_SetsNoLanguageCookie()
    {
        // Another site can post to /account/register?culture=en; before, the cookie was written before antiforgery ran.
        using var client = site.Visitor();

        var posted = await client.PostAsync("/account/register?culture=en", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = "victim@example.test",
            ["__RequestVerificationToken"] = "not-a-valid-token"
        }));

        Assert.Equal(HttpStatusCode.Redirect, posted.StatusCode);   // GracefulAntiforgeryExceptionFilter: back with a notice
        Assert.False(SetsCultureCookie(posted), "a post that failed antiforgery must not set the language");
    }

    [Fact]
    public async Task APostWithAValidToken_ButAlreadyALanguageCookie_KeepsTheVisitorsChoice()
    {
        using var client = site.Visitor();
        var html = await (await client.GetAsync("/account/register?culture=en")).Content.ReadAsStringAsync();

        using var request = new HttpRequestMessage(HttpMethod.Post, "/account/register?culture=en")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = AntiforgeryToken(html) })
        };
        request.Headers.Add("Cookie", CultureCookie + "=c%3Dar%7Cuic%3Dar");
        var posted = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, posted.StatusCode);
        Assert.False(SetsCultureCookie(posted));
    }

    /// <summary>The tests' cookie name (EnglishPages) is the one the test host writes and its language provider reads.</summary>
    [Fact]
    public void TheTestsLanguageCookie_IsTheOneTheTestHostReads()
    {
        var cultureCookie = site.Services.GetRequiredService<Madarik.WebUI.Helpers.CultureCookie>();
        var provider = Madarik.WebUI.Extensions.SitePipelineExtensions.SiteLocalizationOptions(cultureCookie)
            .RequestCultureProviders.OfType<Microsoft.AspNetCore.Localization.CookieRequestCultureProvider>().Single();

        Assert.Equal(EnglishPages.CookieName, cultureCookie.Name);
        Assert.Equal(EnglishPages.CookieName, provider.CookieName);
    }

    [Fact]
    public async Task FormsOnTheBareArabicPage_AreUnchanged()
    {
        using var client = site.Visitor();

        var html = await client.GetStringAsync("/account/register");

        Assert.Contains("lang=\"ar\"", html, StringComparison.Ordinal);
        Assert.Equal("/account/register", FormAction(html, "/account/register"));
        Assert.DoesNotContain("name=\"culture\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetFormsOnTheEnglishPage_CarryTheCultureAsAHiddenField()
    {
        using var client = site.Visitor();

        var html = await client.GetStringAsync("/courses?culture=en");

        var form = Regex.Match(html, "<form id=\"catalogFilterForm\".*?</form>", RegexOptions.Singleline);
        Assert.True(form.Success);
        Assert.Contains("<input type=\"hidden\" name=\"culture\" value=\"en\" />", form.Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/account/register?x=1", "/account/register?x=1&amp;culture=en")]
    [InlineData("/contact#form", "/contact?culture=en#form")]
    [InlineData("/account/login?returnUrl=%2Fstudent", "/account/login?returnUrl=%2Fstudent&amp;culture=en")]
    [InlineData("https://elsewhere.example/post", null)]
    [InlineData("//elsewhere.example/post", null)]
    [InlineData("/\\elsewhere.example/post", null)]
    [InlineData("/culture/setculture", null)]
    [InlineData("/account/login?culture=ar", null)]
    public void PostActions_GetTheCulture_OnlyForThisSite(string action, string? expected)
    {
        Assert.Equal(expected, QueryCulture.AddTo(action, "en"));
    }

    // The framework's English data annotation and model binding texts: "The Email field is required.", "The field Price
    // must be a number.", "The X field is not a valid e-mail address.", "'A' and 'B' do not match.", "The value 'x' is invalid."
    [GeneratedRegex(@"^The .+ field is (required|not a valid)|^The field .+ must |^'.*' and '.*' do not match\.$|^The value '.*' is (not valid|invalid)")]
    private static partial Regex FrameworkEnglish();

    [GeneratedRegex(@"\p{IsArabic}")]
    private static partial Regex ArabicLetter();

    [Theory]
    [InlineData("/account/register", "ar")]
    [InlineData("/account/register", "en")]
    [InlineData("/account/login", "ar")]
    [InlineData("/account/login", "en")]
    [InlineData("/contact", "ar")]
    [InlineData("/contact", "en")]
    public async Task RenderedForms_CarryNoEnglishFrameworkValidationText(string path, string culture)
    {
        using var client = site.Visitor();

        var html = await client.GetStringAsync($"{path}?culture={culture}");

        Assert.Contains("<form", html, StringComparison.Ordinal);
        // data-val-<rule>="message"; its parameters (data-val-length-max) have a second dash.
        var messages = Regex.Matches(html, "data-val-([a-z]+)=\"([^\"]*)\"")
            .Select(m => WebUtility.HtmlDecode(m.Groups[2].Value))
            .ToList();
        var frameworkText = messages.Where(m => FrameworkEnglish().IsMatch(m)).ToList();
        var notArabic = culture == "ar" ? messages.Where(m => !ArabicLetter().IsMatch(m)).ToList() : [];
        Assert.Empty(frameworkText);
        Assert.Empty(notArabic);
    }

    [Fact]
    public async Task TheTermsCheckbox_HasNoImplicitRequiredMessage_OnlyItsOwnLocalizedOne()
    {
        var ar = Resx("SharedResource.ar.resx");
        using var client = site.Visitor();

        var html = await client.GetStringAsync("/account/register?culture=ar");

        var checkbox = Regex.Match(html, "<input[^>]*name=\"AcceptTerms\"[^>]*>").Value;
        Assert.NotEmpty(checkbox);
        Assert.DoesNotContain("data-val-required", checkbox, StringComparison.Ordinal);
        Assert.Contains(ar["AccountRegister_AcceptTermsRequired"], WebUtility.HtmlDecode(checkbox), StringComparison.Ordinal);
    }

    public sealed class ValueTypeForm
    {
        public int Count { get; set; }
        public Guid Id { get; set; }
        public bool Agreed { get; set; }
        public int? Optional { get; set; }

        [Required(ErrorMessage = "Val_RoleRequired")]
        public string Role { get; set; } = "";
    }

    [Fact]
    public void ImplicitlyRequiredValueTypes_GetTheGenericKey_AndABoolIsNotRequired()
    {
        var metadata = site.Services.GetRequiredService<IModelMetadataProvider>();
        ModelMetadata Of(string name) => metadata.GetMetadataForProperty(typeof(ValueTypeForm), name);

        Assert.Equal("Val_Required", Assert.Single(Of(nameof(ValueTypeForm.Count)).ValidatorMetadata.OfType<RequiredAttribute>()).ErrorMessage);
        Assert.Equal("Val_Required", Assert.Single(Of(nameof(ValueTypeForm.Id)).ValidatorMetadata.OfType<RequiredAttribute>()).ErrorMessage);
        Assert.False(Of(nameof(ValueTypeForm.Agreed)).IsRequired);
        Assert.Empty(Of(nameof(ValueTypeForm.Agreed)).ValidatorMetadata.OfType<RequiredAttribute>());
        Assert.Empty(Of(nameof(ValueTypeForm.Optional)).ValidatorMetadata.OfType<RequiredAttribute>());
        Assert.Equal("Val_RoleRequired", Assert.Single(Of(nameof(ValueTypeForm.Role)).ValidatorMetadata.OfType<RequiredAttribute>()).ErrorMessage);
    }
}
