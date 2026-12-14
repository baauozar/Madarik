using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using AngleSharp.Html.Parser;
using Madarik.Domain.Constants;
using Madarik.Domain.Events;
using Madarik.Infrastructure.Identity;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Localization;

/// <summary>
/// Review of audit item 12: the link in an English email-change message ends ...&amp;code=...&amp;culture=en. Followed from the
/// captured email, it opens the confirmation page in English, and its button confirms the change (the code survives the
/// added culture pair).
/// </summary>
public sealed class TheEnglishEmailChangeLinkOpensInEnglishTests(SignedInSite site) : IClassFixture<SignedInSite>
{
    private const string Password = "Correct-Horse-Battery-2026";

    private static readonly Dictionary<string, string> En =
        RepoPaths.LoadResx("SharedResource.en.resx").GroupBy(e => e.Key).ToDictionary(g => g.Key, g => g.First().Value);

    [Fact]
    public async Task TheLinkFromTheEmail_OpensTheEnglishPage_AndConfirmsTheChange()
    {
        var userId = await site.CreateUserAsync(twoFactor: false);
        using (var scope = site.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = await users.FindByIdAsync(userId) ?? throw new InvalidOperationException("no account");
            Assert.True((await users.AddPasswordAsync(user, Password)).Succeeded);
            user.PreferredLanguage = "en";
            Assert.True((await users.UpdateAsync(user)).Succeeded);
        }
        var newEmail = $"{Guid.NewGuid():N}@test.local";

        using (var browser = site.Browser(userId, AppRoles.Student))
        {
            var security = await browser.GetStringAsync("/account/security");
            var request = await browser.PostAsync("/account/security/email", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(security),
                ["newEmail"] = newEmail,
                ["currentPassword"] = Password
            }));
            Assert.Equal(HttpStatusCode.Redirect, request.StatusCode);
        }

        var link = await LinkInTheEmailToAsync(newEmail);
        Assert.EndsWith("&culture=en", link.Query, StringComparison.Ordinal);

        // A different browser (the mailbox), not signed in.
        using var mailbox = site.Visitor();
        var page = await mailbox.GetAsync(link.PathAndQuery);
        var html = await page.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("<html lang=\"en\"", html, StringComparison.Ordinal);
        Assert.Contains(WebUtility.HtmlEncode(En["AccountEmailConfirm_Title"]), html, StringComparison.Ordinal);

        var action = WebUtility.HtmlDecode(Regex.Match(html, "<form action=\"([^\"]*/account/email/confirm[^\"]*)\"").Groups[1].Value);
        var confirmed = await mailbox.PostAsync(action, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(html),
            ["userId"] = Hidden(html, "userId"),
            ["email"] = Hidden(html, "email"),
            ["code"] = Hidden(html, "code")
        }));
        var done = await confirmed.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        Assert.Contains("<html lang=\"en\"", done, StringComparison.Ordinal);
        Assert.Contains(WebUtility.HtmlEncode(En["Ctl_SiteAccountEmail_Changed"]), done, StringComparison.Ordinal);
        Assert.Equal(newEmail, await site.EmailOfAsync(userId));
    }

    private async Task<Uri> LinkInTheEmailToAsync(string email)
    {
        string body = "";
        await site.WithDbAsync(async db =>
        {
            var mails = await db.OutboxMessages.AsNoTracking().Where(m => m.ContentJson.Contains(email)).ToListAsync();
            body = mails
                .Select(m => WebUtility.HtmlDecode(JsonSerializer.Deserialize<EmailRequestedDomainEvent>(m.ContentJson)!.HtmlBody))
                .Single(b => b.Contains("/account/email/confirm?", StringComparison.Ordinal));
        });
        return new Uri(Regex.Match(body, "https?://[^\"\\s<>]+/account/email/confirm\\?[^\"\\s<>]+").Value);
    }

    // Parsed, so neither the attribute order nor the encoding of the value matters.
    private static string Hidden(string html, string name)
        => new HtmlParser().ParseDocument(html).QuerySelector($"input[name='{name}']")?.GetAttribute("value")
           ?? throw new InvalidOperationException($"no {name} field on the page");
}
