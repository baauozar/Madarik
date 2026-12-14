using System.Net;
using Madarik.Application.Common.Interfaces;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// The confirm form posts the userId back (CodeQL #31, "user-controlled bypass"): the code is an Identity token bound to
/// one account, so another account's id with it is refused and that account keeps its address.
/// </summary>
public sealed class EmailChangeLinksBelongToOneAccountTests(SignedInSite site) : IClassFixture<SignedInSite>
{
    private static readonly Dictionary<string, string> En =
        RepoPaths.LoadResx("SharedResource.en.resx").GroupBy(e => e.Key).ToDictionary(g => g.Key, g => g.First().Value);

    [Fact]
    public async Task ConfirmEmailChange_WithAnotherAccountsId_ChangesNothing()
    {
        var a = await site.CreateUserAsync(twoFactor: false);
        var b = await site.CreateUserAsync(twoFactor: false);
        var bEmail = await site.EmailOfAsync(b);
        var newEmail = $"{Guid.NewGuid():N}@test.local";
        string code;
        using (var scope = site.Services.CreateScope())
            code = (await scope.ServiceProvider.GetRequiredService<IIdentityRegistrationService>().CreateEmailChangeCodeAsync(a, newEmail))!;

        using var visitor = site.Visitor().InEnglish();
        // The page opened with the right account's id (it carries the form); the post then names the other account.
        var page = await visitor.GetStringAsync($"/account/email/confirm?userId={a}&email={Uri.EscapeDataString(newEmail)}&code={Uri.EscapeDataString(code)}");
        var response = await visitor.PostAsync("/account/email/confirm", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(page),
            ["userId"] = b,
            ["email"] = newEmail,
            ["code"] = code
        }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(WebUtility.HtmlEncode(En["Ctl_SiteAccountEmail_LinkInvalid"]), await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(bEmail, await site.EmailOfAsync(b));
        Assert.NotEqual(newEmail, await site.EmailOfAsync(a));
    }

    /// <summary>
    /// F9: the page showed whatever the link's "email" said as the address to confirm, so anyone could put text of their
    /// own on a page of the site. A link that is not live for that address gets the general "link not valid" page.
    /// </summary>
    [Fact]
    public async Task ALinkThatIsNotLive_ShowsNoneOfItsText()
    {
        var a = await site.CreateUserAsync(twoFactor: false);
        const string Planted = "support@madarik-help.example - Your account is flagged";

        using var visitor = site.Visitor().InEnglish();
        var html = await visitor.GetStringAsync($"/account/email/confirm?userId={a}&email={Uri.EscapeDataString(Planted)}&code=made-up");

        Assert.DoesNotContain("madarik-help", html, StringComparison.Ordinal);
        Assert.Contains(WebUtility.HtmlEncode(En["Ctl_SiteAccountEmail_LinkInvalid"]), html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ALiveCodeForAnotherAddress_ShowsNeitherAddress()
    {
        var a = await site.CreateUserAsync(twoFactor: false);
        var realNew = $"{Guid.NewGuid():N}@test.local";
        string code;
        using (var scope = site.Services.CreateScope())
            code = (await scope.ServiceProvider.GetRequiredService<IIdentityRegistrationService>().CreateEmailChangeCodeAsync(a, realNew))!;

        using var visitor = site.Visitor().InEnglish();
        var html = await visitor.GetStringAsync($"/account/email/confirm?userId={a}&email=planted%40evil.example&code={Uri.EscapeDataString(code)}");

        Assert.DoesNotContain("evil.example", html, StringComparison.Ordinal);
        Assert.Contains(WebUtility.HtmlEncode(En["Ctl_SiteAccountEmail_LinkInvalid"]), html, StringComparison.Ordinal);
    }
}
