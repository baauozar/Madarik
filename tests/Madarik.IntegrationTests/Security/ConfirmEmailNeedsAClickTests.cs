using System.Net;
using System.Text.RegularExpressions;
using Madarik.Application.Common.Interfaces;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// Link scanners in mail clients open links on their own: the confirmation link shows only a button, and the button (POST) confirms the account.
/// Otherwise an account someone registered with another person's email would be confirmed without the owner clicking anything. The POST redirects (a reload never posts the
/// code again) and uses the general "forms" limit, not the 5-a-minute sign-in bucket: no limit override here on purpose.
/// </summary>
public sealed class ConfirmEmailNeedsAClickTests(TestSite site) : IClassFixture<TestSite>
{
    private static readonly Dictionary<string, string> En =
        RepoPaths.LoadResx("SharedResource.en.resx").GroupBy(e => e.Key).ToDictionary(g => g.Key, g => g.First().Value);

    private async Task<(string UserId, string Code)> NewAccountAsync()
    {
        using var scope = site.Services.CreateScope();
        var identity = scope.ServiceProvider.GetRequiredService<IIdentityRegistrationService>();
        var email = $"confirm-{Guid.NewGuid():N}@academy.test";
        var created = await identity.CreateStudentAsync(email, Password, "Learner", "متعلم", TestClock.NowUtc);
        Assert.True(created.Succeeded);
        var user = await identity.FindByEmailAsync(email);
        return (user!.UserId, (await identity.CreateEmailConfirmationCodeAsync(user.UserId))!);
    }

    private async Task<bool> IsConfirmedAsync(string userId)
    {
        using var scope = site.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IIdentityRegistrationService>().IsEmailConfirmedAsync(userId);
    }

    private const string Password = "Correct-Horse-91!";

    private static async Task<HttpResponseMessage> ClickAsync(HttpClient client, string userId, string code, string password = Password)
    {
        var page = await client.GetAsync($"/account/confirm-email?userId={Uri.EscapeDataString(userId)}&code={Uri.EscapeDataString(code)}");
        var html = WebUtility.HtmlDecode(await page.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains(En["AccountConfirm_Button"], html, StringComparison.Ordinal);
        Assert.Matches("<form[^>]*action=\"/account/confirm-email\"[^>]*method=\"post\"", html);
        Assert.Matches("<input[^>]*name=\"password\"[^>]*type=\"password\"|<input[^>]*type=\"password\"[^>]*name=\"password\"", html);

        var token = Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        return await client.PostAsync("/account/confirm-email", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["userId"] = userId,
            ["code"] = code,
            ["password"] = password
        }));
    }

    /// <summary>
    /// Pre-hijack: the link alone no longer confirms. Someone who signed up first with another person's address could
    /// otherwise have that person's click activate an account whose password only they know.
    /// </summary>
    [Fact]
    public async Task TheRightLinkWithAnotherPassword_ConfirmsNothing_AndSaysWhy()
    {
        var (userId, code) = await NewAccountAsync();
        using var client = site.Visitor().InEnglish();

        var posted = await ClickAsync(client, userId, code, password: "Not-The-Sign-Up-Pass-1!");

        Assert.Equal(HttpStatusCode.BadRequest, posted.StatusCode);   // a refused form, like every other (RefusedFormStatusFilter)
        Assert.Contains(En["Ctl_SiteRegistration_SignUpPasswordDoesNotMatch"], WebUtility.HtmlDecode(await posted.Content.ReadAsStringAsync()), StringComparison.Ordinal);
        Assert.False(await IsConfirmedAsync(userId));
    }

    [Fact]
    public async Task OpeningTheLink_ConfirmsNothing_TheButtonConfirms_AndRedirects()
    {
        var (userId, code) = await NewAccountAsync();
        using var client = site.Visitor().InEnglish();

        var posted = await ClickAsync(client, userId, code);

        Assert.Equal(HttpStatusCode.Redirect, posted.StatusCode);
        Assert.Equal("/account/email-confirmed", posted.Headers.Location?.OriginalString);
        Assert.True(await IsConfirmedAsync(userId));

        var landing = await client.GetAsync("/account/email-confirmed");
        Assert.Contains(En["Ctl_SiteRegistration_YourAccountIsActive"], WebUtility.HtmlDecode(await landing.Content.ReadAsStringAsync()), StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpeningTheLinkAlone_LeavesTheAccountUnconfirmed()
    {
        var (userId, code) = await NewAccountAsync();
        using var client = site.Visitor().InEnglish();

        await client.GetAsync($"/account/confirm-email?userId={Uri.EscapeDataString(userId)}&code={Uri.EscapeDataString(code)}");

        Assert.False(await IsConfirmedAsync(userId));
    }

    [Fact]
    public async Task ASecondClick_StillLandsOnTheSuccessPage()
    {
        var (userId, code) = await NewAccountAsync();
        using var client = site.Visitor().InEnglish();

        Assert.Equal(HttpStatusCode.Redirect, (await ClickAsync(client, userId, code)).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await ClickAsync(client, userId, code)).StatusCode);
    }

    [Fact]
    public async Task AWrongCode_ShowsTheInvalidLinkPage()
    {
        using var client = site.Visitor().InEnglish();

        var posted = await ClickAsync(client, "someone", "abc");

        Assert.Contains(En["Ctl_SiteRegistration_InvalidActivationLink"], WebUtility.HtmlDecode(await posted.Content.ReadAsStringAsync()), StringComparison.Ordinal);
    }
}
