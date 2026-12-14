using System.Net;
using System.Text.RegularExpressions;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// «C#» was drawn «#C» and «.NET» «NET.» on the Arabic instructor dashboard (course table, subtitle), in the profile
/// banner's live line and in the admin's profile review (a bare bdi takes its direction from the first strong letter).
/// Each Latin run is its own left-to-right bdi there; an English field of the review is one left-to-right run whatever the page.
/// </summary>
public sealed class LatinTitlesInTheInstructorAndReviewPagesStayWholeTests
{
    private static string Hidden(string html, string name)
    {
        var match = Regex.Match(html, $"name=\"{name}\" value=\"([^\"]*)\"");
        Assert.True(match.Success, $"no hidden {name} on the page");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    [Fact]
    public async Task ArabicInstructorDashboard_ProfileBanner_AndAdminReview_IsolateCSharpAndDotNet()
    {
        await using var site = new SignedInSite();
        var instructorId = await site.CreateUserAsync();
        var slug = "bidi-" + Guid.NewGuid().ToString("N")[..8];
        await site.WithDbAsync(async db =>
        {
            var category = new Category("Eng " + slug, "هندسة " + slug, "cat-" + slug);
            var profile = new InstructorProfile("Lina", "لينا", "C# Engineer", "مهندسة C#", "Builds web services in C#.", "تبني خدمات الويب بلغة سي شارب.", "Ten years building web services in C# and teaching them.", "عشر سنوات في بناء خدمات الويب وتدريسها للمبتدئين.", null, instructorId);
            db.AddRange(category, profile);
            await db.SaveChangesAsync();
            db.Add(new Course("C# Basics", "أساسيات C#", slug, "Valid description here.", "وصف صالح هنا.",
                0m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, profile.Id, status: CourseStatus.Published));
            await db.SaveChangesAsync();
        });
        using var instructor = site.Browser(instructorId, AppRoles.Instructor);
        using var admin = site.Browser(await site.CreateUserAsync(), AppRoles.Admin);

        var dashboard = WebUtility.HtmlDecode(await instructor.GetStringAsync("/instructor/dashboard"));
        Assert.Contains("<bdi dir=\"ltr\" class=\"latin\">C#</bdi>", dashboard, StringComparison.Ordinal);   // course title and subtitle

        var form = await instructor.GetStringAsync("/instructor/profile");
        var saved = await instructor.PostAsync("/instructor/profile", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(form),
            ["rowVersion"] = Hidden(form, "rowVersion"),
            ["requestRowVersion"] = Hidden(form, "requestRowVersion"),
            ["FullNameEn"] = "Lina",
            ["FullNameAr"] = "لينا",
            ["TitleEn"] = ".NET Core Engineer",
            ["TitleAr"] = "مهندسة .NET",
            ["BioSummaryEn"] = "Builds web services in C#.",
            ["BioSummaryAr"] = "تبني خدمات الويب بلغة سي شارب.",
            ["BioFullEn"] = "Ten years building web services in C# and teaching them.",
            ["BioFullAr"] = "عشر سنوات في بناء خدمات الويب وتدريسها للمبتدئين.",
        }));
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);

        var banner = WebUtility.HtmlDecode(await instructor.GetStringAsync("/instructor/profile"));
        Assert.Contains("<bdi dir=\"ltr\" class=\"latin\">C#</bdi>", banner[banner.IndexOf("profile-review__live", StringComparison.Ordinal)..], StringComparison.Ordinal);

        Guid requestId = default;
        await site.WithDbAsync(async db => requestId = (await db.InstructorProfileChangeRequests.AsNoTracking()
            .SingleAsync(r => r.Status == ProfileChangeStatus.Pending)).Id);

        var queue = WebUtility.HtmlDecode(await admin.GetStringAsync("/admin/profile-changes"));
        Assert.Contains("تغيّر حقلان", queue, StringComparison.Ordinal);   // only titles changed: the count, never the unchanged name

        var review = WebUtility.HtmlDecode(await admin.GetStringAsync($"/admin/profile-changes/{requestId}"));
        Assert.Contains("<bdi dir=\"ltr\">C# Engineer</bdi>", review, StringComparison.Ordinal);            // English field: one LTR run
        Assert.Contains("<bdi dir=\"ltr\">.NET Core Engineer</bdi>", review, StringComparison.Ordinal);
        Assert.Contains("<bdi dir=\"ltr\" class=\"latin\">C#</bdi>", review, StringComparison.Ordinal);      // Arabic field: Latin run isolated
        Assert.Contains("<bdi dir=\"ltr\" class=\"latin\">.NET</bdi>", review, StringComparison.Ordinal);
    }
}
