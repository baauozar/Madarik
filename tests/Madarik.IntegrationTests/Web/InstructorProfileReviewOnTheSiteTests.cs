using System.Net;
using System.Text.RegularExpressions;
using Madarik.Domain.Constants;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Identity;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// The publication gate through the real pipeline (output cache included): an instructor's edit does not reach
/// /instructors in either language until an admin approves it on the review page, and then it does at once.
/// </summary>
public sealed class InstructorProfileReviewOnTheSiteTests
{
    private const string NewNameEn = "Rania Haddad";
    private const string NewNameAr = "رانيا حداد";

    private static string Hidden(string html, string name)
    {
        var match = Regex.Match(html, $"name=\"{name}\" value=\"([^\"]*)\"");
        Assert.True(match.Success, $"no hidden {name} on the page");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    private static async Task<string> PageAsync(HttpClient visitor, string url)
    {
        var response = await visitor.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task InstructorsPage_ShowsTheApprovedTextWhileAChangeWaits_AndTheNewTextAfterApproval_InBothLanguages()
    {
        await using var site = new SignedInSite();
        var instructorId = await site.CreateInstructorWithProfileAsync();   // live: Lina / لينا
        // Approve re-reads the owner's stored role (SEC-14), not the test browser's role claim.
        using (var scope = site.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            Assert.True((await users.AddToRoleAsync((await users.FindByIdAsync(instructorId))!, AppRoles.Instructor)).Succeeded);
        }
        using var instructor = site.Browser(instructorId, AppRoles.Instructor);
        using var admin = site.Browser(await site.CreateUserAsync(), AppRoles.Admin);
        using var visitor = site.Visitor();

        var form = await instructor.GetStringAsync("/instructor/profile");
        var saved = await instructor.PostAsync("/instructor/profile", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(form),
            ["rowVersion"] = Hidden(form, "rowVersion"),
            ["requestRowVersion"] = Hidden(form, "requestRowVersion"),
            ["FullNameEn"] = NewNameEn,
            ["FullNameAr"] = NewNameAr,
            ["TitleEn"] = "Backend engineer",
            ["TitleAr"] = "مهندسة خوادم",
            ["BioSummaryEn"] = "Builds web services in C#.",
            ["BioSummaryAr"] = "تبني خدمات الويب بلغة سي شارب.",
            ["BioFullEn"] = "Ten years building web services in C# and teaching them.",
            ["BioFullAr"] = "عشر سنوات في بناء خدمات الويب وتدريسها للمبتدئين.",
        }));
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);

        // Pending: both languages still show the approved names.
        var arabic = await PageAsync(visitor, "/instructors");
        var english = await PageAsync(visitor, "/instructors?culture=en");
        Assert.Contains("لينا", arabic, StringComparison.Ordinal);
        Assert.DoesNotContain(NewNameAr, arabic, StringComparison.Ordinal);
        Assert.Contains("Lina", english, StringComparison.Ordinal);
        Assert.DoesNotContain(NewNameEn, english, StringComparison.Ordinal);

        Guid requestId = default;
        await site.WithDbAsync(async db => requestId = (await db.InstructorProfileChangeRequests.AsNoTracking()
            .SingleAsync(r => r.Status == ProfileChangeStatus.Pending)).Id);
        var queue = await admin.GetStringAsync("/admin/profile-changes");
        Assert.Contains($"/admin/profile-changes/{requestId}", queue, StringComparison.Ordinal);

        var review = await admin.GetStringAsync($"/admin/profile-changes/{requestId}");
        var approved = await admin.PostAsync("/admin/profile-changes/approve", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(review),
            ["requestId"] = requestId.ToString(),
            ["requestRowVersion"] = Hidden(review, "requestRowVersion"),
            ["profileRowVersion"] = Hidden(review, "profileRowVersion"),
        }));
        Assert.Equal(HttpStatusCode.Redirect, approved.StatusCode);

        Assert.Contains(NewNameAr, await PageAsync(visitor, "/instructors"), StringComparison.Ordinal);
        Assert.Contains(NewNameEn, await PageAsync(visitor, "/instructors?culture=en"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheQueueAndTheReviewPage_AreNotFoundForAnInstructor()
    {
        await using var site = new SignedInSite();
        var instructorId = await site.CreateInstructorWithProfileAsync();
        using var instructor = site.Browser(instructorId, AppRoles.Instructor);

        var queue = await instructor.GetAsync("/admin/profile-changes");
        var review = await instructor.GetAsync($"/admin/profile-changes/{Guid.NewGuid()}");

        Assert.NotEqual(HttpStatusCode.OK, queue.StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, review.StatusCode);
    }
}
