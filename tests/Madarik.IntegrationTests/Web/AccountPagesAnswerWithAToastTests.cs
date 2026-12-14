using System.Net;
using System.Text.RegularExpressions;
using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Constants;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// The account pages (sign-in, sign-up, reset, confirmation, sign-out) used to answer in silence or with one inline message
/// only: the owner saw no notification of what happened. Each outcome now also shows a typed toast, and the refusals stay
/// the same text for an unknown email, a wrong password and a locked account (no account enumeration).
/// </summary>
public sealed class AccountPagesAnswerWithAToastTests(AccountPagesAnswerWithAToastTests.Site site)
    : IClassFixture<AccountPagesAnswerWithAToastTests.Site>
{
    public sealed class Site : SignedInSite
    {
        protected override void ConfigureSettings(IWebHostBuilder builder)
        {
            builder.UseSetting("RateLimiting:AuthPerMinute", "1000");
        }
    }

    private static readonly Dictionary<string, string> En =
        RepoPaths.LoadResx("SharedResource.en.resx").GroupBy(e => e.Key).ToDictionary(g => g.Key, g => g.First().Value);

    private static string Token(string html) =>
        WebUtility.HtmlDecode(Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value);

    /// <summary>The toast type and text rendered by Components/_Toast, or null when the page has no toast.</summary>
    private static (string Type, string Text)? Toast(string html)
    {
        var match = Regex.Match(html, "<div class=\"toast\" data-type=\"(\\w+)\".*?<p class=\"toast__body\">.*?</span>(.*?)</p>", RegexOptions.Singleline);
        return match.Success ? (match.Groups[1].Value, WebUtility.HtmlDecode(match.Groups[2].Value).Trim()) : null;
    }

    private async Task<string> ReadAsync(HttpResponseMessage response) => WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

    private async Task<HttpResponseMessage> PostFormAsync(HttpClient client, string path, Dictionary<string, string> fields)
    {
        var page = await client.GetStringAsync(path);
        fields["__RequestVerificationToken"] = Token(page);
        return await client.PostAsync(path, new FormUrlEncodedContent(fields));
    }

    /// <summary>
    /// The attempts left must be read before the next try: the sentence sits in the form, above the fields, not in a
    /// toast in a far corner (or over the header on a phone).
    /// </summary>
    [Fact]
    public async Task WrongSignIn_ShowsTheAttemptsLeftOnce_InTheForm()
    {
        using var client = site.Visitor().InEnglish();

        var response = await PostFormAsync(client, "/account/login", new()
        {
            ["Email"] = $"nobody-{Guid.NewGuid():N}@academy.test",
            ["Password"] = "Wrong-Password-1!"
        });
        var html = await ReadAsync(response);

        Assert.Null(Toast(html));
        var expected = string.Format(System.Globalization.CultureInfo.InvariantCulture, En["Ctl_SiteAccount_WrongSignInLeftFew"], 4);
        Assert.Single(Regex.Matches(html, Regex.Escape(expected)));
        var summary = html.IndexOf("data-error-summary", StringComparison.Ordinal);
        Assert.True(summary >= 0 && summary < html.IndexOf(expected, StringComparison.Ordinal), "the reason sits in the form's alert");
        Assert.True(html.IndexOf(expected, StringComparison.Ordinal) < html.IndexOf("name=\"Email\"", StringComparison.Ordinal), "above the fields");
    }

    [Fact]
    public async Task ASecondVisit_ToTheSignInPage_ShowsNoOldToast()
    {
        using var client = site.Visitor().InEnglish();
        await PostFormAsync(client, "/account/login", new() { ["Email"] = "a@academy.test", ["Password"] = "Wrong-Password-1!" });

        Assert.Null(Toast(await client.GetStringAsync("/account/login")));
    }

    [Fact]
    public async Task ForgotPassword_AnswersTheSameInfoToast_ForAnyEmail()
    {
        using var client = site.Visitor().InEnglish();

        var response = await PostFormAsync(client, "/account/forgot-password", new() { ["Email"] = $"nobody-{Guid.NewGuid():N}@academy.test" });
        var toast = Toast(await ReadAsync(response));

        Assert.NotNull(toast);
        Assert.Equal("info", toast.Value.Type);
        Assert.Equal(En["Toast_ResetLinkSent"], toast.Value.Text);
    }

    [Fact]
    public async Task ConfirmingTheEmail_RedirectsToALandingPage_ThatShowsASuccessToastOnce()
    {
        string userId, code;
        using (var scope = site.Services.CreateScope())
        {
            var identity = scope.ServiceProvider.GetRequiredService<IIdentityRegistrationService>();
            var email = $"toast-{Guid.NewGuid():N}@academy.test";
            Assert.True((await identity.CreateStudentAsync(email, "Correct-Horse-91!", "Learner", "متعلم", TestClock.NowUtc)).Succeeded);
            userId = (await identity.FindByEmailAsync(email))!.UserId;
            code = (await identity.CreateEmailConfirmationCodeAsync(userId))!;
        }
        using var client = site.Visitor().InEnglish();

        var landing = await PostFormAsync(client, $"/account/confirm-email?userId={Uri.EscapeDataString(userId)}&code={Uri.EscapeDataString(code)}",
            new() { ["userId"] = userId, ["code"] = code, ["password"] = "Correct-Horse-91!" });
        Assert.Equal(HttpStatusCode.Redirect, landing.StatusCode);

        var first = Toast(await client.GetStringAsync("/account/email-confirmed"));
        Assert.NotNull(first);
        Assert.Equal("success", first.Value.Type);
        Assert.Equal(En["Toast_EmailConfirmed"], first.Value.Text);
        Assert.Null(Toast(await client.GetStringAsync("/account/email-confirmed")));
    }

    [Fact]
    public async Task SigningOut_LandsOnTheHomePage_WithAnInfoToast()
    {
        var userId = await site.CreateUserAsync(twoFactor: false);
        using var browser = site.Browser(userId, AppRoles.Student).InEnglish();

        var dashboard = await browser.GetStringAsync("/student/dashboard");
        var response = await browser.PostAsync("/account/logout", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = Token(dashboard)
        }));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        SignedInSite.ForgetSignIn(browser);   // the browser drops the sign-in cookie; the toast stays in TempData

        var toast = Toast(await browser.GetStringAsync("/"));
        Assert.NotNull(toast);
        Assert.Equal("info", toast.Value.Type);
        Assert.Equal(En["Toast_SignedOut"], toast.Value.Text);
    }

    [Fact]
    public async Task ThePasswordToggle_ControlsEveryPasswordField_OfEveryAccountPage()
    {
        using var client = site.Visitor().InEnglish();
        foreach (var path in new[]
                 {
                     "/account/login", "/account/register", "/account/reset-password?email=a%40academy.test&code=abc"
                 })
        {
            var html = await client.GetStringAsync(path);
            var toggles = Regex.Matches(html, "data-reveal-toggle aria-controls=\"([^\"]+)\" aria-pressed=\"false\"").Select(m => m.Groups[1].Value).ToList();
            var passwords = Regex.Matches(html, "<input id=\"([^\"]+)\"[^>]*type=\"password\"").Select(m => m.Groups[1].Value).ToList();

            Assert.NotEmpty(passwords);
            Assert.Equal(passwords.Order(), toggles.Order());
        }
    }
}
