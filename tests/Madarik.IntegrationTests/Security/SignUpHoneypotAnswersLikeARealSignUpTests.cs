using System.Net;
using System.Text.RegularExpressions;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.Hosting;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// A filled honeypot used to redirect to the home page, so a bot could tell it was caught. It now gets the same redirect
/// as a real sign-up (the confirmation page) and no account is created.
/// </summary>
public sealed class SignUpHoneypotAnswersLikeARealSignUpTests(SignUpHoneypotAnswersLikeARealSignUpTests.Site site)
    : IClassFixture<SignUpHoneypotAnswersLikeARealSignUpTests.Site>
{
    public sealed class Site : TestSite
    {
        protected override void ConfigureSettings(IWebHostBuilder builder)
            => builder.UseSetting("RateLimiting:AuthPerMinute", "1000");
    }

    private static string Token(string html) =>
        WebUtility.HtmlDecode(Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value);

    private async Task<HttpResponseMessage> RegisterAsync(string email, string? honeypot)
    {
        using var client = site.Visitor();
        var html = await client.GetStringAsync("/account/register");
        var form = new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = Token(html),
            ["SelectedRole"] = "Student",
            ["FullName"] = "Sara Ali",
            ["Email"] = email,
            ["Password"] = "A-long-enough-password-1",
            ["ConfirmPassword"] = "A-long-enough-password-1",
            ["AcceptTerms"] = "true",
        };
        if (honeypot is not null)
            form["WebsiteHoneypot"] = honeypot;
        using var content = new FormUrlEncodedContent(form);
        return await client.PostAsync("/account/register", content);
    }

    [Fact]
    public async Task AFilledHoneypot_GetsTheSameRedirectAsARealSignUp()
    {
        var real = await RegisterAsync($"real-{Guid.NewGuid():N}@academy.test", null);
        var bot = await RegisterAsync($"bot-{Guid.NewGuid():N}@academy.test", "http://spam.example");

        Assert.Equal(HttpStatusCode.Redirect, real.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, bot.StatusCode);
        Assert.Equal(real.Headers.Location!.ToString(), bot.Headers.Location!.ToString());
        Assert.Contains("register-confirmation", bot.Headers.Location!.ToString(), StringComparison.Ordinal);
    }
}
