using System.Net;
using Madarik.Application.Common.Interfaces;
using Madarik.Infrastructure.Identity;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Middlewares;
using Madarik.WebUI.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// The human check on the running site, with Cloudflare replaced by a double: register, resend
/// confirmation, forgot password and the contact form refuse a post without a passed check and send no command; an
/// outage under OnOutage=Allow lets the form through; Cloudflare's script and frame are allowed in the CSP of those
/// pages and posts only, and the check sets no cookie of its own.
/// </summary>
public sealed class HumanCheckGuardsTheApprovedFormsTests(HumanCheckGuardsTheApprovedFormsTests.Site site)
    : IClassFixture<HumanCheckGuardsTheApprovedFormsTests.Site>
{
    public sealed class Site : TestSite
    {
        public FakeHumanCheckVerifier Verifier { get; } = new();

        protected override void ConfigureSettings(IWebHostBuilder builder)
        {
            builder.UseSetting("RateLimiting:AuthPerMinute", "1000");
            builder.UseSetting("Security:Turnstile:SiteKey", TestHumanCheck.TestSiteKey);
            builder.UseSetting("Security:Turnstile:SecretKey", TestHumanCheck.TestSecretKey);
            builder.UseSetting("Security:Turnstile:Enabled", "true");
        }

        protected override void ConfigureServices(IServiceCollection services)
        {
            services.RemoveAll<IHumanCheckVerifier>();
            services.AddSingleton<IHumanCheckVerifier>(Verifier);
        }
    }

    private static readonly Dictionary<string, string> En =
        RepoPaths.LoadResx("SharedResource.en.resx").GroupBy(e => e.Key).ToDictionary(g => g.Key, g => g.First().Value);

    [Fact]
    public async Task ARegistrationWithoutTheCheck_IsRefused_AndCreatesNoAccount()
    {
        site.Verifier.Answer = HumanCheckOutcome.Passed;
        using var client = site.Visitor().InEnglish();
        var email = $"no-check-{Guid.NewGuid():N}@academy.test";

        var response = await PostAsync(client, "/account/register", "/account/register", Registration(email));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(En["HumanCheck_Refused"], WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()));
        Assert.Contains(site.Verifier.Calls, c => c.Action == HumanCheckActions.Register && c.Token is null);
        using var scope = site.Services.CreateScope();
        Assert.Null(await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(email));
    }

    [Fact]
    public async Task ARegistrationWithAPassedCheck_GoesOn()
    {
        site.Verifier.Answer = HumanCheckOutcome.Passed;
        using var client = site.Visitor().InEnglish();
        var email = $"checked-{Guid.NewGuid():N}@academy.test";

        var response = await PostAsync(client, "/account/register", "/account/register", Registration(email), token: "solved");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("/account/register-confirmation", response.Headers.Location!.OriginalString, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AResendWithoutTheCheck_GoesBackToTheResendForm()
    {
        site.Verifier.Answer = HumanCheckOutcome.Passed;
        using var client = site.Visitor();

        var response = await PostAsync(client, "/account/login", "/account/resend-confirmation",
            new() { ["email"] = $"resend-{Guid.NewGuid():N}@academy.test" });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/account/login#resend", response.Headers.Location!.OriginalString);
        Assert.Contains(site.Verifier.Calls, c => c.Action == HumanCheckActions.ResendConfirmation);
    }

    [Fact]
    public async Task AForgotPasswordPostWithoutTheCheck_IsRefused()
    {
        site.Verifier.Answer = HumanCheckOutcome.Passed;
        using var client = site.Visitor().InEnglish();

        var response = await PostAsync(client, "/account/forgot-password", "/account/forgot-password",
            new() { ["Email"] = "someone@academy.test" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(En["HumanCheck_Refused"], WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()));
    }

    [Fact]
    public async Task AContactMessageWithARefusedCheck_IsRefused_AndKeepsWhatWasTyped()
    {
        site.Verifier.Answer = HumanCheckOutcome.Refused;
        using var client = site.Visitor().InEnglish();

        var response = await PostAsync(client, "/contact", "/contact", ContactMessage(), token: "forged");
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(En["HumanCheck_Refused"], html);
        Assert.Contains("I would like to ask about the course schedule.", html);
        Assert.Contains(site.Verifier.Calls, c => c.Action == HumanCheckActions.Contact && c.Token == "forged");
    }

    [Fact]
    public async Task AnOutageUnderAllow_LetsTheContactMessageThrough()
    {
        site.Verifier.Answer = HumanCheckOutcome.Unavailable;
        try
        {
            using var client = site.Visitor().InEnglish();

            var response = await PostAsync(client, "/contact", "/contact", ContactMessage(), token: "while-cloudflare-is-down");

            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Equal("/thank-you", response.Headers.Location!.OriginalString);
        }
        finally
        {
            site.Verifier.Answer = HumanCheckOutcome.Passed;
        }
    }

    [Theory]
    [InlineData("/account/register")]
    [InlineData("/account/login")]
    [InlineData("/account/forgot-password")]
    [InlineData("/contact")]
    public async Task TheFormPages_AllowCloudflaresScriptAndFrame(string path)
    {
        using var client = site.Visitor();

        var csp = Csp(await client.GetAsync(path));

        Assert.Contains($"script-src 'self' {SecurityHeadersMiddleware.HumanCheckSource};", csp, StringComparison.Ordinal);
        Assert.Contains($"{SecurityHeadersMiddleware.HumanCheckSource};", csp[csp.IndexOf("frame-src", StringComparison.Ordinal)..], StringComparison.Ordinal);
        Assert.Contains("connect-src 'self';", csp, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARefusedPost_KeepsCloudflareInItsPolicy_SoTheWidgetCanBeSolvedAgain()
    {
        using var client = site.Visitor();

        var response = await PostAsync(client, "/account/forgot-password", "/account/forgot-password", new() { ["Email"] = "someone@academy.test" });

        Assert.Contains(SecurityHeadersMiddleware.HumanCheckSource, Csp(response), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/courses")]
    [InlineData("/blog")]
    [InlineData("/account/reset-password?email=a%40b.test&code=x")]
    [InlineData("/no-such-page")]
    public async Task EveryOtherPage_KeepsTheStrictPolicy(string path)
    {
        using var client = site.Visitor();

        Assert.DoesNotContain("cloudflare", Csp(await client.GetAsync(path)), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task WithTheCheckOff_TheFormPagesKeepTheStrictPolicy()
    {
        await using var off = new TestSite();
        using var client = off.Visitor();

        Assert.DoesNotContain("cloudflare", Csp(await client.GetAsync("/account/register")), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TheCheck_SetsNoCookieOfItsOwn()
    {
        await using var off = new TestSite();
        using var withCheck = site.Visitor();
        using var withoutCheck = off.Visitor();

        foreach (var path in new[] { "/contact", "/account/register" })
        {
            Assert.Equal(CookieNames(await withoutCheck.GetAsync(path)), CookieNames(await withCheck.GetAsync(path)));
        }
    }

    private static string Csp(HttpResponseMessage response) => string.Join(" ", response.Headers.GetValues("Content-Security-Policy"));

    private static string[] CookieNames(HttpResponseMessage response)
        => response.Headers.TryGetValues("Set-Cookie", out var cookies)
            ? [.. cookies.Select(c => c[..c.IndexOf('=')]).Order(StringComparer.Ordinal)]
            : [];

    private static Dictionary<string, string> Registration(string email) => new()
    {
        ["FullName"] = "Test Learner",
        ["Email"] = email,
        ["Password"] = "Quiet-Harbor-7419!",
        ["ConfirmPassword"] = "Quiet-Harbor-7419!",
        ["SelectedRole"] = "Student",
        ["AcceptTerms"] = "true",
    };

    private static Dictionary<string, string> ContactMessage() => new()
    {
        ["FullName"] = "Lina Haddad",
        ["Phone"] = "",
        ["Email"] = "lina.nophone@academy.test",
        ["Subject"] = "A question",
        ["Message"] = "I would like to ask about the course schedule.",
    };

    private static async Task<HttpResponseMessage> PostAsync(
        HttpClient client, string formPage, string action, Dictionary<string, string> fields, string? token = null)
    {
        var form = await client.GetStringAsync(formPage);
        fields["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(form);
        if (token is not null)
            fields[HumanCheckGate.TokenField] = token;
        using var content = new FormUrlEncodedContent(fields);
        return await client.PostAsync(action, content);
    }
}
