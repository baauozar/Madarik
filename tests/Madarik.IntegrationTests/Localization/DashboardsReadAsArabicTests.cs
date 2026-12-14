using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Localization;

/// <summary>
/// The dashboards read «1 طالباً · 2 المدرّسون», «نشر كورس جديد» and «الإيرادات التجريبية (Demo revenue)», and the
/// notes link showed «(md.)» because the English part flipped inside the Arabic line.
/// </summary>
public sealed class DashboardsReadAsArabicTests(SignedInSite site) : IClassFixture<SignedInSite>
{
    private Task<string> ArabicDashboardAsync(string role) => ArabicDashboardAsync(site, role);

    private static async Task<string> ArabicDashboardAsync(SignedInSite site, string role)
    {
        var userId = role == AppRoles.Instructor ? await site.CreateInstructorWithProfileAsync() : await site.CreateUserAsync("Huda Ali", "هدى علي");
        using var browser = site.Browser(userId, role);
        var page = role == AppRoles.Admin ? "/admin" : $"/{role.ToLowerInvariant()}/dashboard";
        var response = await browser.GetAsync($"{page}?culture=ar");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(AppRoles.Admin)]
    [InlineData(AppRoles.Instructor)]
    [InlineData(AppRoles.Student)]
    public async Task SummaryLines_PutTheLabelBeforeTheNumber(string role)
    {
        var html = await ArabicDashboardAsync(role);

        var summary = Regex.Match(html, "<ul class=\"summary\">(.*?)</ul>", RegexOptions.Singleline);
        Assert.True(summary.Success, $"no summary line on the {role} dashboard");
        var items = Regex.Matches(summary.Groups[1].Value, "<li>(.*?)</li>", RegexOptions.Singleline).Select(m => m.Groups[1].Value).ToList();
        Assert.NotEmpty(items);
        // «الدورات 3», never «3 الدورات»: the Arabic label first, then the figure.
        Assert.All(items, item => Assert.Matches(@"^<span>\p{IsArabic}[^<]*</span> <b>", item));
    }

    /// <summary>An invariant over every Arabic text in the resource file.</summary>
    [Fact]
    public void ArabicTexts_SayDawra_AndCarryNoEnglishGloss()
    {
        var arabic = XDocument.Load(Path.Combine(RepoPaths.Root, "src", "Madarik.WebUI", "Resources", "SharedResource.ar.resx"))
            .Root!.Elements("data").Select(d => (Key: (string)d.Attribute("name")!, Value: (string?)d.Element("value") ?? ""));

        Assert.DoesNotContain(arabic, e => e.Value.Contains("كورس", StringComparison.Ordinal));
        // «(.md)» flips to «(md.)» in an Arabic line; an English gloss after the Arabic says the same thing twice.
        // Formats and product names in brackets (CSV, HTTPS, JSON, 2FA, GitHub) stay: they have no Arabic name.
        Assert.DoesNotContain(arabic, e => e.Value.Contains("(.", StringComparison.Ordinal));
        string[] glosses = ["(Demo revenue)", "(Order Refunds)", "(Admin Audit Trail)", "(Q&A Inbox)", "(Pinned)", "(Gross)", "(Outbox Pattern)", "(RBAC)", "Outbox Queue)"];
        Assert.DoesNotContain(arabic, e => glosses.Any(g => e.Value.Contains(g, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task AdminOverview_DoesNotOfferDeleteOnEveryRow()
    {
        // Its own site: the overview is cached, and the row must be there before the first visit. It lists only courses that wait for a decision.
        await using var ownSite = new SignedInSite();
        var instructor = await ownSite.CreateInstructorWithProfileAsync();
        await ownSite.WithDbAsync(async db =>
        {
            var profile = await db.InstructorProfiles.SingleAsync(p => p.ApplicationUserId == instructor);
            var category = new Category($"Overview {Guid.NewGuid():N}", "نظرة", $"overview-{Guid.NewGuid():N}");
            db.AddRange(category, new Course("Overview course", "دورة النظرة", $"overview-{Guid.NewGuid():N}", "Valid description here.", "وصف صالح هنا.",
                10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, profile.Id, false, 0, 60, CourseStatus.PendingReview));
            await db.SaveChangesAsync();
        });

        var html = await ArabicDashboardAsync(ownSite, AppRoles.Admin);

        Assert.Contains("دورة النظرة", html, StringComparison.Ordinal);
        Assert.DoesNotMatch("<form[^>]*action=\"[^\"]*/delete\"", html);
    }
}
