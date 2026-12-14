using System.Net;
using System.Text.RegularExpressions;
using Madarik.Application.Common.Interfaces;
using Madarik.Infrastructure.Identity;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// SEC-04 through the running site: a reset link that activates an account never activated asks the owner for their name
/// and the terms, and stores them; without a live link the reset page and its refusals are the same text for an unknown
/// address, an account never activated and an activated one.
/// </summary>
public sealed class TheResetPageTellsNothingWithoutTheLinkTests(TheResetPageTellsNothingWithoutTheLinkTests.Site site)
    : IClassFixture<TheResetPageTellsNothingWithoutTheLinkTests.Site>
{
    public sealed class Site : SignedInSite
    {
        protected override void ConfigureSettings(IWebHostBuilder builder)
        {
            builder.UseSetting("RateLimiting:AuthPerMinute", "1000");
        }
    }

    private const string NewPassword = "Owner-Pass-2026!";

    private static string Token(string html) =>
        WebUtility.HtmlDecode(Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value);

    /// <summary>The page without what differs on every request (antiforgery token, CSP nonce) or echoes the request (address, code).</summary>
    private static string Comparable(string html, string email, string code) =>
        Regex.Replace(Regex.Replace(html, "(name=\"__RequestVerificationToken\" type=\"hidden\" value=\")[^\"]+", "$1"), "nonce=\"[^\"]*\"", "nonce")
            .Replace(email, "EMAIL", StringComparison.Ordinal)
            .Replace(WebUtility.UrlEncode(email), "EMAIL", StringComparison.Ordinal)
            .Replace(code, "CODE", StringComparison.Ordinal);

    private static string ResetPath(string email, string code) =>
        $"/account/reset-password?email={Uri.EscapeDataString(email)}&code={Uri.EscapeDataString(code)}";

    private async Task<(string Email, string UserId)> SignUpAsync(bool activated)
    {
        using var scope = site.Services.CreateScope();
        var identity = scope.ServiceProvider.GetRequiredService<IIdentityRegistrationService>();
        var email = $"reset-{Guid.NewGuid():N}@academy.test";
        Assert.True((await identity.CreateStudentAsync(email, "Squatter-Pass-2026!", "Squatter", "دخيل", TestClock.NowUtc)).Succeeded);
        var userId = (await identity.FindByEmailAsync(email))!.UserId;
        if (activated)
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = (await users.FindByIdAsync(userId))!;
            user.EmailConfirmed = true;
            Assert.True((await users.UpdateAsync(user)).Succeeded);
        }
        return (email, userId);
    }

    private async Task<string> ResetCodeAsync(string userId)
    {
        using var scope = site.Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<IIdentityRegistrationService>().CreatePasswordResetCodeAsync(userId))!;
    }

    private async Task<ApplicationUser> StoredAsync(string userId)
    {
        using var scope = site.Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByIdAsync(userId))!;
    }

    private static async Task<(HttpStatusCode Status, string Html)> PostAsync(HttpClient client, string email, string code, Dictionary<string, string>? extra = null)
    {
        var page = await client.GetStringAsync(ResetPath(email, code));
        var fields = new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = Token(page),
            ["Email"] = email,
            ["Token"] = code,
            ["NewPassword"] = NewPassword,
            ["ConfirmNewPassword"] = NewPassword
        };
        foreach (var (key, value) in extra ?? [])
            fields[key] = value;
        var response = await client.PostAsync("/account/reset-password", new FormUrlEncodedContent(fields));
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task TheOwner_ActivatesTheAccount_WithTheirOwnNameAndConsent()
    {
        var (email, userId) = await SignUpAsync(activated: false);
        var code = await ResetCodeAsync(userId);
        using var client = site.Visitor().InEnglish();

        // Without the details nothing is saved: the squatter's account stays as it was, still not activated.
        await PostAsync(client, email, code);
        var untouched = await StoredAsync(userId);
        Assert.False(untouched.EmailConfirmed);
        Assert.Equal("Squatter", untouched.FullNameEn);

        var (status, _) = await PostAsync(client, email, code, new() { ["FullName"] = "Real Owner", ["AcceptTerms"] = "true" });

        Assert.Equal(HttpStatusCode.OK, status);
        var stored = await StoredAsync(userId);
        Assert.True(stored.EmailConfirmed);
        Assert.Equal("Real Owner", stored.FullNameEn);
        Assert.Equal("Real Owner", stored.FullNameAr);
        Assert.NotNull(stored.TermsAcceptedAtUtc);
    }

    [Fact]
    public async Task AnActivatedAccount_ResetsAsBefore_AndKeepsItsName()
    {
        var (email, userId) = await SignUpAsync(activated: true);
        var code = await ResetCodeAsync(userId);
        using var client = site.Visitor().InEnglish();

        await PostAsync(client, email, code, new() { ["FullName"] = "Someone Else", ["AcceptTerms"] = "true" });

        var stored = await StoredAsync(userId);
        Assert.Equal("Squatter", stored.FullNameEn);   // the name it signed up with
        Assert.Equal(TestClock.NowUtc, stored.TermsAcceptedAtUtc);
        using var scope = site.Services.CreateScope();
        Assert.True(await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().CheckPasswordAsync(stored, NewPassword));
    }

    [Fact]
    public async Task WithoutALiveLink_ThePageAndItsRefusal_AreTheSame_ForEveryKindOfAddress()
    {
        var unknown = $"nobody-{Guid.NewGuid():N}@academy.test";
        var (unactivated, _) = await SignUpAsync(activated: false);
        var (activated, _) = await SignUpAsync(activated: true);
        const string madeUp = "bWFkZS11cA";
        using var client = site.Visitor().InEnglish();

        var pages = new List<string>();
        var refusals = new List<string>();
        var detailedRefusals = new List<string>();
        foreach (var email in new[] { unknown, unactivated, activated })
        {
            pages.Add(Comparable(await client.GetStringAsync(ResetPath(email, madeUp)), email, madeUp));
            var (status, html) = await PostAsync(client, email, madeUp);
            refusals.Add($"{(int)status} {Comparable(html, email, madeUp)}");
            var (detailedStatus, detailed) = await PostAsync(client, email, madeUp, new() { ["FullName"] = "A", ["AcceptTerms"] = "false" });
            detailedRefusals.Add($"{(int)detailedStatus} {Comparable(detailed, email, madeUp)}");
        }

        Assert.All(pages, p => Assert.Equal(pages[0], p));
        Assert.All(refusals, r => Assert.Equal(refusals[0], r));
        Assert.All(detailedRefusals, r => Assert.Equal(detailedRefusals[0], r));
    }
}
