using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Madarik.Application.Features.Mail;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI;
using Madarik.WebUI.Areas.Admin.Controllers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// The admin message and composer pages through the running site: the preview is a frame with
/// no powers, what a sender typed is shown as text, every new address refuses a non-admin, and the limit texts carry their numbers.
/// </summary>
public sealed partial class AdminMailPagesThroughTheSiteTests(SignedInSite site) : IClassFixture<SignedInSite>
{
    [GeneratedRegex("<iframe[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex IframeTag();

    [GeneratedRegex("name=\"SendToken\" value=\"([^\"]+)\"")]
    private static partial Regex SendTokenField();

    private static FormUrlEncodedContent Form(params (string Name, string Value)[] fields)
        => new(fields.ToDictionary(f => f.Name, f => f.Value));

    private async Task<(HttpClient Admin, string Token)> AdminWithComposeTokenAsync(string path = "/admin/mail/compose")
    {
        var admin = site.Browser(await site.CreateUserAsync("Admin", "مدير"), AppRoles.Admin);
        return (admin, SignedInSite.AntiforgeryToken(await admin.GetStringAsync(path)));
    }

    [Fact]
    public async Task MailPreview_IsASandboxedFrameWithoutScripts()
    {
        var (admin, token) = await AdminWithComposeTokenAsync();
        using var _ = admin;

        var response = await admin.PostAsync("/admin/mail/preview", Form(
            ("__RequestVerificationToken", token), ("To", "someone@mail.org"), ("Subject", "Hello there"),
            ("Body", "# Title\n\nSome **bold** words."), ("Language", "English"), ("Direction", "LeftToRight")));
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var frame = Assert.Single(IframeTag().Matches(html)).Value;
        Assert.Contains("sandbox", frame, StringComparison.Ordinal);
        Assert.Contains("srcdoc=", frame, StringComparison.Ordinal);
        // No script, no same-origin: nothing in the email can run or reach the site.
        Assert.DoesNotContain("allow-scripts", frame, StringComparison.Ordinal);
        Assert.DoesNotContain("allow-same-origin", frame, StringComparison.Ordinal);
        // The logo's mail-client address points at the site's own file, so nothing external loads.
        Assert.DoesNotContain("cid:logo", html, StringComparison.Ordinal);
        Assert.Contains("/img/logo-mark.svg", frame, StringComparison.Ordinal);
        Assert.Contains("name=\"SendToken\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMessageAndItsReply_WhatTheSenderAndTheAdminTyped_IsShownAsText()
    {
        var messageId = Guid.Empty;
        await site.WithDbAsync(async db =>
        {
            var message = new ContactMessage("Visitor <i>Name</i>", "0100000000", "visitor@mail.org",
                "Subject <u>underlined</u>", "Body <script>alert(1)</script> and <b>bold</b>");
            db.ContactMessages.Add(message);
            await db.SaveChangesAsync();
            messageId = message.Id;
        });
        var (admin, token) = await AdminWithComposeTokenAsync($"/admin/mail/compose?messageId={messageId}");
        using var _ = admin;

        // English page: the Arabic page isolates each Latin run in its own <bdi>, which splits the entity text.
        var before = await admin.GetStringAsync($"/admin/messages/details/{messageId}?culture=en");
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", before, StringComparison.Ordinal);
        Assert.Contains("Subject &lt;u&gt;underlined&lt;/u&gt;", before, StringComparison.Ordinal);
        Assert.Contains("Visitor &lt;i&gt;Name&lt;/i&gt;", before, StringComparison.Ordinal);
        Assert.DoesNotContain("<script>alert(1)</script>", before, StringComparison.Ordinal);
        Assert.DoesNotContain("<u>underlined</u>", before, StringComparison.Ordinal);

        // The admin types HTML in the reply: the preview renders it, the send stores it, and the details page shows it as text.
        var draft = new (string, string)[]
        {
            ("__RequestVerificationToken", token), ("ContactMessageId", messageId.ToString()), ("RowVersion", ""),
            ("Body", "<img src=x onerror=alert(1)> and **bold**"), ("Language", "English"), ("Direction", "LeftToRight")
        };
        var preview = await admin.PostAsync("/admin/mail/preview", Form(draft));
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        var sendToken = SendTokenField().Matches(await preview.Content.ReadAsStringAsync()).Last().Groups[1].Value;   // the real send, after the test send

        var send = await admin.PostAsync("/admin/mail/send", Form([.. draft, ("SendToken", WebUtility.HtmlDecode(sendToken))]));
        Assert.Equal(HttpStatusCode.Redirect, send.StatusCode);

        var after = await admin.GetStringAsync($"/admin/messages/details/{messageId}?culture=en");
        Assert.Contains("&lt;img src=x onerror=alert(1)&gt;", after, StringComparison.Ordinal);
        Assert.DoesNotContain("<img src=x", after, StringComparison.Ordinal);
        Assert.Contains("<strong>bold</strong>", after, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/admin/messages")]
    [InlineData("/admin/messages/index")]
    public async Task AdminMessagesIndex_SendsNoStore_AndAnswersOnBothAddresses(string path)
    {
        using var admin = site.Browser(await site.CreateUserAsync("Admin", "مدير"), AppRoles.Admin);

        var response = await admin.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString() ?? "", StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AdminMessagesIndex_AtTheShortAddress_RefusesAStudentLikeTheLongOne()
    {
        using var student = site.Browser(await site.CreateUserAsync("Reader", "قارئ"), AppRoles.Student);

        var shortAddress = await student.GetAsync("/admin/messages");
        var longAddress = await student.GetAsync("/admin/messages/index");

        Assert.NotEqual(HttpStatusCode.OK, shortAddress.StatusCode);
        Assert.Equal(longAddress.StatusCode, shortAddress.StatusCode);
    }

    [Theory]
    [InlineData("/admin/mail/compose")]
    [InlineData("/admin/mail/sent")]
    [InlineData("/admin/messages/index")]
    public async Task TheAdminMailAndMessagePages_RefuseAStudentAndAVisitor(string path)
    {
        var student = site.Browser(await site.CreateUserAsync("Reader", "قارئ"), AppRoles.Student);
        using var visitor = site.Visitor();
        using var _ = student;

        foreach (var browser in new[] { student, visitor })
        {
            var response = await browser.GetAsync(path);
            Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
            Assert.NotEqual(HttpStatusCode.InternalServerError, response.StatusCode);
        }
    }

    [Theory]
    [InlineData("/admin/mail/preview")]
    [InlineData("/admin/mail/send")]
    [InlineData("/admin/mail/edit")]
    [InlineData("/admin/messages/refund")]
    [InlineData("/admin/messages/close")]
    public async Task TheAdminMailAndMessagePosts_RefuseAStudent_AndStoreNothing(string path)
    {
        var student = site.Browser(await site.CreateUserAsync("Reader", "قارئ"), AppRoles.Student);
        using var _ = student;
        // A valid antiforgery token from a page the student may open: only the role check stands between the post and the handler.
        var token = SignedInSite.AntiforgeryToken(await student.GetStringAsync("/contact"));

        var response = await student.PostAsync(path, Form(
            ("__RequestVerificationToken", token), ("To", "someone@mail.org"), ("Subject", "Hello there"), ("Body", "Text"),
            ("Language", "English"), ("Direction", "LeftToRight"), ("messageId", Guid.NewGuid().ToString())));

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEqual(HttpStatusCode.InternalServerError, response.StatusCode);
        await site.WithDbAsync(async db => Assert.False(await db.OfficialEmails.IgnoreQueryFilters().AnyAsync(e => e.ToEmail == "someone@mail.org")));
    }

    [Theory]
    [InlineData("ar", "dir=\"rtl\"", "بريد جديد")]
    [InlineData("en", "dir=\"ltr\"", "New email")]
    public async Task TheComposePage_RendersInArabicAndEnglish_WithNoPlaceholderLeftOver(string culture, string direction, string title)
    {
        var (admin, _) = await AdminWithComposeTokenAsync();
        using var _ = admin;

        var html = WebUtility.HtmlDecode(await admin.GetStringAsync($"/admin/mail/compose?culture={culture}"));

        Assert.Contains(direction, html, StringComparison.Ordinal);
        Assert.Contains(title, html, StringComparison.Ordinal);
        Assert.Contains("data-tool=\"bold\"", html, StringComparison.Ordinal);
        Assert.Contains("<code dir=\"ltr\">**bold**</code>", html, StringComparison.Ordinal);
        // Only the form: the layout has its own "Table: {0}" template for a script to fill.
        var start = html.IndexOf("x-data=\"mailComposer\"", StringComparison.Ordinal);
        var page = html[start..html.IndexOf("</form>", start, StringComparison.Ordinal)];
        Assert.DoesNotContain("{0}", page, StringComparison.Ordinal);
        Assert.DoesNotContain("{1}", page, StringComparison.Ordinal);
        // The sending limits in the text are the numbers the handler enforces (30 an hour, 150 a day).
        Assert.Contains(SendOfficialEmailCommandHandler.PerAdminPerHour.ToString(CultureInfo.InvariantCulture), html, StringComparison.Ordinal);
        Assert.Contains(SendOfficialEmailCommandHandler.SitePerDay.ToString(CultureInfo.InvariantCulture), html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheLimitsNote_NamesTheNumbersTheHandlerEnforces()
    {
        var (admin, _) = await AdminWithComposeTokenAsync();
        using var _ = admin;

        var html = WebUtility.HtmlDecode(await admin.GetStringAsync("/admin/mail/compose?culture=en"));

        Assert.Contains(
            $"Sending limit: {SendOfficialEmailCommandHandler.PerAdminPerHour} an hour for each admin and {SendOfficialEmailCommandHandler.SitePerDay} a day for the whole site.",
            html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("en", SendOfficialEmailOutcome.HourlyLimitReached, "30", "10:20")]
    [InlineData("en", SendOfficialEmailOutcome.DailyLimitReached, "150", "10:20")]
    [InlineData("ar", SendOfficialEmailOutcome.HourlyLimitReached, "30", "10:20")]
    [InlineData("ar", SendOfficialEmailOutcome.DailyLimitReached, "150", "10:20")]
    public void TheLimitNotice_ShowsItsNumberAndTheRetryTime_NeverAPlaceholder(string culture, SendOfficialEmailOutcome outcome, string limit, string retryAt)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = new CultureInfo(culture);
        try
        {
            using var scope = site.Services.CreateScope();
            var localizer = scope.ServiceProvider.GetRequiredService<IStringLocalizer<SharedResource>>();
            var result = new SendOfficialEmailResult(outcome, RetryAfter: TimeSpan.FromMinutes(20));

            var text = MailController.LimitText(localizer, result, new DateTime(2026, 12, 14, 10, 0, 0, DateTimeKind.Utc));

            Assert.Contains(limit, text, StringComparison.Ordinal);
            Assert.Contains(retryAt, text, StringComparison.Ordinal);
            Assert.DoesNotContain("{", text, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = previous;
        }
    }
}
