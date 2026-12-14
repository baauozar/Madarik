using System.Net;
using System.Text.RegularExpressions;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static Madarik.IntegrationTests.Web.RefusedFormHtml;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// A refused admin form came back empty: the new-instructor, new-article and new-course dialogs closed and lost what was
/// typed, and a refused row edit opened nothing. Each now comes back with the dialog or the row open and the text kept.
/// </summary>
public sealed class AdminFailedFormsKeepTheirInputTests(SignedInSite site) : IClassFixture<SignedInSite>
{
    [Fact]
    public async Task AdminNewInstructor_Refused_ReopensTheDialogWithWhatWasTyped()
    {
        var adminId = await site.CreateUserAsync();
        using var admin = site.Browser(adminId, AppRoles.Admin);
        var page = await admin.GetStringAsync("/admin/Instructors/Index");

        using var post = new HttpRequestMessage(HttpMethod.Post, "/admin/Instructors/Create");
        post.Headers.Referrer = new Uri(admin.BaseAddress!, "/admin/Instructors/Index?page=1");   // sent by the browser
        post.Content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(page),
            ["FullNameEn"] = "Nadia Karim",
            ["FullNameAr"] = "نادية كريم",
            ["TitleEn"] = "Data engineer",
            ["TitleAr"] = "مهندسة بيانات",
            ["BioSummaryEn"] = "Too short",   // under the validator's 15 characters: used to reach the command and fail as a 500
            ["BioSummaryAr"] = "نبذة مختصرة عن خبرتها الطويلة",
        });
        var response = await admin.SendAsync(post);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Matches("<dialog id=\"modalAdminNewInstructor\"[^>]*data-dialog-reopen=\"true\"", html);
        // The language switch returns to the list the form was sent from, not to the POST-only /create address.
        Assert.Contains("name=\"returnUrl\" value=\"/admin/Instructors/Index?page=1\"", html, StringComparison.Ordinal);
        Assert.NotEmpty(ErrorText(html, "err-BioSummaryEn"));
        Assert.Contains("value=\"Nadia Karim\"", html, StringComparison.Ordinal);
    }

    private async Task<Guid> BlogCategoryAsync()
    {
        var category = new Category($"Journal {Guid.NewGuid():N}", "مجلة", $"journal-{Guid.NewGuid():N}");
        await site.WithDbAsync(async db => { db.Add(category); await db.SaveChangesAsync(); });
        return category.Id;
    }

    [Fact]
    public async Task AdminNewArticle_Refused_ReopensTheDialogWithTheArticleAsTyped()
    {
        var categoryId = await BlogCategoryAsync();
        using var admin = site.Browser(await site.CreateUserAsync(), AppRoles.Admin);
        var page = await admin.GetStringAsync("/admin/blog/index");

        var response = await admin.PostAsync("/admin/blog/createpost", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(page),
            ["titleEn"] = "",   // refused: the long body below used to be lost with a redirect
            ["titleAr"] = "مقال كتبه المشرف",
            ["excerptEn"] = "An excerpt typed by hand",
            ["excerptAr"] = "مقتطف مكتوب",
            ["contentHtmlEn"] = "<p>A long body the admin wrote for an hour.</p>",
            ["contentHtmlAr"] = "<p>نص طويل</p>",
            ["categoryId"] = categoryId.ToString(),
        }));
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Matches("<dialog id=\"modalNewBlogPost\"[^>]*data-dialog-reopen=\"true\"", html);
        Assert.NotEmpty(ErrorText(html, "err-titleEn"));
        Assert.Contains("A long body the admin wrote for an hour.", html, StringComparison.Ordinal);
        Assert.Contains("value=\"مقال كتبه المشرف\"", html, StringComparison.Ordinal);
        Assert.Matches($"<option value=\"{categoryId}\" selected", html);
        await site.WithDbAsync(async db => Assert.False(await db.BlogPosts.AnyAsync(p => p.TitleAr == "مقال كتبه المشرف")));
    }

    [Fact]
    public async Task AdminArticleEdit_Refused_StaysOnTheEditorWithTheText()
    {
        var categoryId = await BlogCategoryAsync();
        var post = new BlogPost("Saved title", "عنوان محفوظ", $"edit-post-{Guid.NewGuid():N}", "Excerpt", "مقتطف", "<p>x</p>", "<p>س</p>", "/c.jpg", categoryId, "Author");
        await site.WithDbAsync(async db => { db.Add(post); await db.SaveChangesAsync(); });
        using var admin = site.Browser(await site.CreateUserAsync(), AppRoles.Admin);
        var page = await admin.GetStringAsync($"/admin/blog/edit/{post.Id}");

        var response = await admin.PostAsync("/admin/blog/update", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(page),
            ["blogPostId"] = post.Id.ToString(),
            ["rowVersion"] = "",
            ["titleEn"] = "Edited title",
            ["titleAr"] = "عنوان معدّل",
            ["excerptEn"] = new string('e', 501),
            ["excerptAr"] = "مقتطف",
            ["contentHtmlEn"] = "<p>Edited body kept after the refusal.</p>",
            ["contentHtmlAr"] = "<p>س</p>",
            ["categoryId"] = categoryId.ToString(),
        }));
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("action=\"/admin/blog/update\"", html, StringComparison.Ordinal);
        Assert.Contains("data-error-summary", html, StringComparison.Ordinal);
        Assert.Contains("Edited body kept after the refusal.", html, StringComparison.Ordinal);
        Assert.Contains("value=\"Edited title\"", html, StringComparison.Ordinal);
        await site.WithDbAsync(async db => Assert.Equal("Saved title", (await db.BlogPosts.SingleAsync(p => p.Id == post.Id)).TitleEn));
    }

    [Fact]
    public async Task AdminInstructorEdit_Refused_OpensThatRowWithWhatWasTyped()
    {
        var instructorId = await site.CreateInstructorWithProfileAsync();
        Guid profileId = default;
        await site.WithDbAsync(async db => profileId = (await db.InstructorProfiles.SingleAsync(p => p.ApplicationUserId == instructorId)).Id);
        using var admin = site.Browser(await site.CreateUserAsync(), AppRoles.Admin);
        var page = await admin.GetStringAsync("/admin/Instructors/Index");

        var response = await admin.PostAsync("/admin/instructors/update", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(page),
            ["instructorId"] = profileId.ToString(),
            ["rowVersion"] = "",
            ["FullNameEn"] = "Name typed again",
            ["FullNameAr"] = "اسم معدّل",
            ["TitleEn"] = "Engineer",
            ["TitleAr"] = "مهندسة",
            ["BioSummaryEn"] = "Too short",
            ["BioSummaryAr"] = "نبذة مختصرة عن خبرتها الطويلة",
        }));
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("value=\"Name typed again\"", html, StringComparison.Ordinal);
        Assert.Contains("data-error-summary", html, StringComparison.Ordinal);
        Assert.Single(Regex.Matches(html, "<details class=\"disclose\" open"));
        // The new-instructor dialog stays empty and closed.
        // Razor keeps an empty data-* attribute, so main.js opens only data-dialog-reopen="true".
        Assert.DoesNotMatch("<dialog id=\"modalAdminNewInstructor\"[^>]*data-dialog-reopen=\"true\"", html);
    }

    [Fact]
    public async Task AdminNewCourse_Refused_ReopensTheDialogWithTheCourseAsTyped()
    {
        await BlogCategoryAsync();
        using var admin = site.Browser(await site.CreateUserAsync(), AppRoles.Admin);
        var page = await admin.GetStringAsync("/admin/courses");
        // The pickers come from the cached dashboard query: take a category the page already lists.
        var categoryId = Regex.Match(page, @"name=""CategoryId""[^>]*>\s*<option value="""">[^<]*</option>\s*<option value=""([^""]+)""").Groups[1].Value;
        Assert.NotEmpty(categoryId);

        var response = await admin.PostAsync("/admin/courses/create", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(page),
            ["TitleEn"] = "Course typed by the admin",
            ["TitleAr"] = "دورة كتبها المشرف",
            ["Price"] = "25",
            ["PromoVideoEmbedUrl"] = "https://player.vimeo.com/video/67957799",
            ["CategoryId"] = categoryId.ToString(),
            ["DescriptionEn"] = "Too short",
            ["DescriptionAr"] = "وصف طويل بما يكفي لهذه الدورة الجديدة",
            ["isPopular"] = "true",
        }));
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Matches("<dialog id=\"modalAdminNewCourse\"[^>]*data-dialog-reopen=\"true\"", html);
        Assert.NotEmpty(ErrorText(html, "err-DescriptionEn"));
        Assert.Contains("value=\"Course typed by the admin\"", html, StringComparison.Ordinal);
        Assert.Matches($"<option value=\"{categoryId}\" selected", html);
        Assert.Matches("name=\"isPopular\" value=\"true\" checked", html);
    }

    /// <summary>
    /// Razor writes data-dialog-reopen="" when the value is null (data-* attributes are never dropped), so a selector on the
    /// bare attribute opened the new-instructor dialog on every visit. An invariant over every script: the dialogs are
    /// reopened by data-dialog-reopen="true" only, never by the bare attribute.
    /// </summary>
    [Fact]
    public void OnlyARefusedDialog_OpensByItself()
    {
        var scripts = Directory.EnumerateFiles(RepoPaths.WebUi("Scripts"), "*.js", SearchOption.AllDirectories)
            .Select(f => (File: Path.GetFileName(f), Text: File.ReadAllText(f)))
            .Where(s => s.Text.Contains("data-dialog-reopen", StringComparison.Ordinal))
            .ToList();

        Assert.NotEmpty(scripts);
        Assert.All(scripts, s => Assert.False(Regex.IsMatch(s.Text, @"\[data-dialog-reopen\]"), $"{s.File} selects the bare data-dialog-reopen attribute"));
        Assert.Contains(scripts, s => s.Text.Contains("[data-dialog-reopen=\\\"true\\\"]", StringComparison.Ordinal)
                                      || s.Text.Contains("[data-dialog-reopen=\"true\"]", StringComparison.Ordinal)
                                      || s.Text.Contains("[data-dialog-reopen='true']", StringComparison.Ordinal));
    }
}
