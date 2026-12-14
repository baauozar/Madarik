using System.Net;
using System.Text.RegularExpressions;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static Madarik.IntegrationTests.Web.RefusedFormHtml;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// A refused form came back empty or silent: the shared field never refilled what was typed, the instructor profile
/// showed no message, and the two curriculum forms on one page shared their ids (label and error went to the other form).
/// The admin dialogs and row edits are in <see cref="AdminFailedFormsKeepTheirInputTests"/>.
/// </summary>
public sealed class FailedFormsKeepTheirInputTests(SignedInSite site) : IClassFixture<SignedInSite>
{
    [Fact]
    public async Task InstructorProfile_TooLongBio_ShowsTheErrorAndKeepsTheText()
    {
        var userId = await site.CreateInstructorWithProfileAsync();
        using var browser = site.Browser(userId, AppRoles.Instructor);
        var form = await browser.GetStringAsync("/instructor/profile");

        var response = await browser.PostAsync("/instructor/profile", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(form),
            ["FullNameEn"] = "Lina Haddad",
            ["FullNameAr"] = "لينا حداد",
            ["TitleEn"] = "Engineer",
            ["TitleAr"] = "مهندسة",
            ["BioSummaryEn"] = "A summary typed by hand",
            ["BioSummaryAr"] = "ملخص مكتوب باليد",
            ["BioFullEn"] = new string('x', 4001),
            ["BioFullAr"] = "نبذة كاملة مكتوبة هنا للاختبار",
        }));
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotEmpty(ErrorText(html, "err-BioFullEn"));
        Assert.Empty(ErrorText(html, "err-BioFullAr"));
        Assert.Contains("A summary typed by hand", html, StringComparison.Ordinal);
        Assert.Contains("maxlength=\"4000\"", html, StringComparison.Ordinal);
    }

    /// <summary>The builder's data-reopen attribute: the refused form's kind, mode, owner, typed values and reasons.</summary>
    private static System.Text.Json.JsonElement Reopen(string rawHtml)
    {
        var match = Regex.Match(rawHtml, "data-reopen=\"([^\"]*)\"");
        Assert.True(match.Success && match.Groups[1].Value.Length > 0, "the page carries no data-reopen");
        return System.Text.Json.JsonDocument.Parse(WebUtility.HtmlDecode(match.Groups[1].Value)).RootElement.Clone();
    }

    [Fact]
    public async Task Curriculum_RefusedSection_KeepsItsText_InItsOwnFormOnly_WithUniqueIds()
    {
        var userId = await site.CreateInstructorWithProfileAsync();
        Guid courseId = default;
        await site.WithDbAsync(async db =>
        {
            var profile = await db.InstructorProfiles.SingleAsync(p => p.ApplicationUserId == userId);
            var category = new Category($"Cat {Guid.NewGuid():N}", "تصنيف", $"cat-{Guid.NewGuid():N}");
            var course = new Course("Forms course", "دورة النماذج", $"forms-{Guid.NewGuid():N}", "Valid description here.", "وصف صالح هنا.",
                10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, profile.Id, false, 0, 60, CourseStatus.Draft);
            db.AddRange(category, course, new CourseSection(course.Id, "First", "الأولى", 1));
            await db.SaveChangesAsync();
            courseId = course.Id;
        });
        using var browser = site.Browser(userId, AppRoles.Instructor);
        var page = await browser.GetStringAsync($"/instructor/curriculum?courseId={courseId}");
        AssertIdsAreUnique(page);

        var response = await browser.PostAsync("/instructor/curriculum/create-section", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(page),
            ["Section.CourseId"] = courseId.ToString(),
            ["Section.TitleEn"] = "",
            ["Section.TitleAr"] = "عنوان كتبه المدرّس",
            ["Section.DisplayOrder"] = "2",
        }));
        // Post, redirect, get: the refusal rides in TempData and the address stays the builder's.
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("/instructor/curriculum", response.Headers.Location!.OriginalString, StringComparison.Ordinal);
        var raw = await browser.GetStringAsync(response.Headers.Location);
        AssertIdsAreUnique(raw);
        // The builder opens the same form again (Scripts/builder.js): kind, mode, what was typed and the reasons travel in data-reopen.
        var reopen = Reopen(raw);
        Assert.Equal("section", reopen.GetProperty("Kind").GetString());
        Assert.Equal("add", reopen.GetProperty("Mode").GetString());
        Assert.Equal("عنوان كتبه المدرّس", reopen.GetProperty("Typed").GetProperty("Section.TitleAr").GetString());
        Assert.NotEmpty(reopen.GetProperty("Reasons").EnumerateArray());
    }

    [Fact]
    public async Task Curriculum_LessonWithoutASection_ComesBackWithTheErrorAndTheText()
    {
        var userId = await site.CreateInstructorWithProfileAsync();
        Guid courseId = default;
        await site.WithDbAsync(async db =>
        {
            var profile = await db.InstructorProfiles.SingleAsync(p => p.ApplicationUserId == userId);
            var category = new Category($"Cat {Guid.NewGuid():N}", "تصنيف", $"cat-{Guid.NewGuid():N}");
            var course = new Course("Lesson course", "دورة الدروس", $"lessons-{Guid.NewGuid():N}", "Valid description here.", "وصف صالح هنا.",
                10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, profile.Id, false, 0, 60, CourseStatus.Draft);
            db.AddRange(category, course, new CourseSection(course.Id, "First", "الأولى", 1), new CourseSection(course.Id, "Second", "الثانية", 2));
            await db.SaveChangesAsync();
            courseId = course.Id;
        });
        using var browser = site.Browser(userId, AppRoles.Instructor);
        var page = await browser.GetStringAsync($"/instructor/curriculum?courseId={courseId}");
        // The target section comes from where the form was opened, never from a field to choose.
        Assert.DoesNotContain("Lecture.CourseSectionId\" ", page, StringComparison.Ordinal);

        var response = await browser.PostAsync("/instructor/curriculum/create-lecture", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(page),
            ["Lecture.CourseId"] = courseId.ToString(),
            ["Lecture.TitleEn"] = "A lesson typed with care",
            ["Lecture.TitleAr"] = "درس مكتوب بعناية",
            ["Lecture.DurationFormatted"] = "10:00",
            ["Lecture.DisplayOrder"] = "1",
        }));
        // Post, redirect, get: the refusal rides in TempData and the address stays the builder's.
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("/instructor/curriculum", response.Headers.Location!.OriginalString, StringComparison.Ordinal);
        var raw = await browser.GetStringAsync(response.Headers.Location);
        var reopen = Reopen(raw);
        Assert.Equal("lesson", reopen.GetProperty("Kind").GetString());
        Assert.Equal("A lesson typed with care", reopen.GetProperty("Typed").GetProperty("Lecture.TitleEn").GetString());
        Assert.NotEmpty(reopen.GetProperty("Reasons").EnumerateArray());
        await site.WithDbAsync(async db => Assert.False(await db.CourseLectures.AnyAsync(l => l.TitleEn == "A lesson typed with care")));
    }

    [Fact]
    public async Task Register_Refused_KeepsTheEmail_ButNeverThePassword()
    {
        using var visitor = site.Visitor();
        var form = await visitor.GetStringAsync("/account/register");

        var response = await visitor.PostAsync("/account/register", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(form),
            ["SelectedRole"] = AppRoles.Student,
            ["FullNameEn"] = "Sara Ali",
            ["FullNameAr"] = "سارة علي",
            ["Email"] = "sara.refused@academy.test",
            ["Password"] = "Typed-Secret-Pass-2026",
            ["ConfirmPassword"] = "Typed-Secret-Pass-2026",
            // no AcceptTerms: the form is refused and re-rendered
        }));
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("sara.refused@academy.test", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Typed-Secret-Pass-2026", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Contact_RefusedMessage_IsShownAgainWithWhatWasTyped()
    {
        using var visitor = site.Visitor();
        var form = await visitor.GetStringAsync("/contact");

        var response = await visitor.PostAsync("/contact", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(form),
            ["FullName"] = "Omar Saleh",
            ["Phone"] = "",
            ["Email"] = "omar@academy.test",
            ["Subject"] = "",
            ["Message"] = "A long question typed with care about group enrolment.",
        }));
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        // The phone number is optional: only the empty subject is refused.
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotEmpty(ErrorText(html, "err-Subject"));
        Assert.Empty(ErrorText(html, "err-Phone"));
        Assert.Contains("A long question typed with care about group enrolment.", html, StringComparison.Ordinal);
        Assert.Contains("value=\"Omar Saleh\"", html, StringComparison.Ordinal);
        Assert.Contains("maxlength=\"4000\"", html, StringComparison.Ordinal);
        await site.WithDbAsync(async db => Assert.False(await db.ContactMessages.AnyAsync(m => m.Email == "omar@academy.test")));
    }

    [Fact]
    public async Task Contact_WithoutAPhoneNumber_IsAccepted()
    {
        using var visitor = site.Visitor();
        var form = await visitor.GetStringAsync("/contact");

        var response = await visitor.PostAsync("/contact", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(form),
            ["FullName"] = "Lina Haddad",
            ["Phone"] = "",
            ["Email"] = "lina.nophone@academy.test",
            ["Subject"] = "A question",
            ["Message"] = "I would like to ask about the course schedule.",
        }));

        Assert.True(response.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Found or HttpStatusCode.SeeOther, response.StatusCode.ToString());
        await site.WithDbAsync(async db => Assert.True(await db.ContactMessages.AnyAsync(m => m.Email == "lina.nophone@academy.test")));
    }

    [Fact]
    public async Task BlogComment_Refused_ReRendersTheArticleWithWhatWasTyped()
    {
        var slug = $"forms-post-{Guid.NewGuid():N}";
        await site.WithDbAsync(async db =>
        {
            var category = new Category($"Blog {Guid.NewGuid():N}", "مدونة", $"blog-{Guid.NewGuid():N}");
            db.AddRange(category, new BlogPost("Forms post", "مقال النماذج", slug, "Excerpt", "مقتطف", "<p>x</p>", "<p>س</p>", "/c.jpg", category.Id, "Author"));
            await db.SaveChangesAsync();
        });
        using var visitor = site.Visitor().InEnglish();
        var page = await visitor.GetStringAsync($"/blog/{slug}");
        var postId = Regex.Match(page, "name=\"BlogPostId\" value=\"([^\"]+)\"").Groups[1].Value;

        var response = await visitor.PostAsync("/blog/post-comment", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(page),
            ["BlogPostId"] = postId,
            ["Slug"] = slug,
            ["Name"] = "Huda Reader",
            ["Email"] = "huda@academy.test",
            ["Message"] = new string('m', 2001),
        }));
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotEmpty(ErrorText(html, "err-Message"));
        Assert.Contains("value=\"Huda Reader\"", html, StringComparison.Ordinal);
        Assert.Contains("Forms post", html, StringComparison.Ordinal);
        // The language link goes back to the article: this page answers at the POST-only /blog/post-comment.
        Assert.Contains($"returnUrl={Uri.EscapeDataString("/blog/" + slug)}\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("returnUrl=%2Fblog%2Fpost-comment", html, StringComparison.Ordinal);
    }

    private async Task<(string UserId, Guid CourseId, Guid SectionId, Guid LectureId)> InstructorCourseAsync()
    {
        var userId = await site.CreateInstructorWithProfileAsync();
        Guid courseId = default, sectionId = default, lectureId = default;
        await site.WithDbAsync(async db =>
        {
            var profile = await db.InstructorProfiles.SingleAsync(p => p.ApplicationUserId == userId);
            var category = new Category($"Cat {Guid.NewGuid():N}", "تصنيف", $"cat-{Guid.NewGuid():N}");
            var course = new Course("Row course", "دورة الصفوف", $"rows-{Guid.NewGuid():N}", "Valid description here.", "وصف صالح هنا.",
                10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, profile.Id, false, 0, 60, CourseStatus.Draft);
            var section = new CourseSection(course.Id, "Saved section", "قسم محفوظ", 1);
            var lecture = new CourseLecture(section.Id, "Saved lesson", "درس محفوظ", "10:00", 1);
            db.AddRange(category, course, section, lecture);
            await db.SaveChangesAsync();
            (courseId, sectionId, lectureId) = (course.Id, section.Id, lecture.Id);
        });
        return (userId, courseId, sectionId, lectureId);
    }

    [Fact]
    public async Task Curriculum_RefusedSectionEdit_OpensThatRowOnly_WithWhatWasTyped()
    {
        var (userId, courseId, sectionId, _) = await InstructorCourseAsync();
        using var browser = site.Browser(userId, AppRoles.Instructor);
        var page = await browser.GetStringAsync($"/instructor/curriculum?courseId={courseId}");

        var response = await browser.PostAsync("/instructor/curriculum/update-section", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(page),
            ["courseId"] = courseId.ToString(),
            ["sectionId"] = sectionId.ToString(),
            ["rowVersion"] = "",
            ["titleEn"] = "",
            ["titleAr"] = "قسم كتبه المدرّس للتو",
            ["displayOrder"] = "1",
        }));
        // Post, redirect, get: the refusal rides in TempData and the address stays the builder's.
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("/instructor/curriculum", response.Headers.Location!.OriginalString, StringComparison.Ordinal);
        var raw = await browser.GetStringAsync(response.Headers.Location);
        // Only that section's own form opens again, with what was typed and the reasons.
        var reopen = Reopen(raw);
        Assert.Equal("section", reopen.GetProperty("Kind").GetString());
        Assert.Equal("edit", reopen.GetProperty("Mode").GetString());
        Assert.Equal(sectionId.ToString(), reopen.GetProperty("Owner").GetString());
        Assert.Equal("قسم كتبه المدرّس للتو", reopen.GetProperty("Typed").GetProperty("titleAr").GetString());
        Assert.NotEmpty(reopen.GetProperty("Reasons").EnumerateArray());
        AssertIdsAreUnique(raw);
    }

    [Fact]
    public async Task Curriculum_RefusedQuizQuestion_KeepsTheQuestionAndTheAnswer()
    {
        var (userId, courseId, sectionId, _) = await InstructorCourseAsync();
        using var browser = site.Browser(userId, AppRoles.Instructor);
        var page = await browser.GetStringAsync($"/instructor/curriculum?courseId={courseId}");

        var response = await browser.PostAsync("/instructor/curriculum/create-quiz-question", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(page),
            ["courseId"] = courseId.ToString(),
            ["courseSectionId"] = sectionId.ToString(),
            ["quizTitleEn"] = "Checkpoint",
            ["quizTitleAr"] = "مراجعة",
            ["questionTextEn"] = "",
            ["questionTextAr"] = "أي فهرس يغطي الاستعلام؟",
            ["optionA"] = "One",
            ["optionB"] = "Two",
            ["optionC"] = "Three",
            ["optionD"] = "Four",
            ["correctOptionIndex"] = "2",
        }));
        // Post, redirect, get: the refusal rides in TempData and the address stays the builder's.
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith("/instructor/curriculum", response.Headers.Location!.OriginalString, StringComparison.Ordinal);
        var raw = await browser.GetStringAsync(response.Headers.Location);
        var reopen = Reopen(raw);
        Assert.Equal("quiz", reopen.GetProperty("Kind").GetString());
        Assert.Equal(sectionId.ToString(), reopen.GetProperty("Owner").GetString());
        var typed = reopen.GetProperty("Typed");
        Assert.Equal("أي فهرس يغطي الاستعلام؟", typed.GetProperty("questionTextAr").GetString());
        Assert.Equal("2", typed.GetProperty("correctOptionIndex").GetString());
        Assert.NotEmpty(reopen.GetProperty("Reasons").EnumerateArray());
    }

    [Fact]
    public async Task Announcement_Refused_KeepsTheText()
    {
        var (userId, courseId, _, _) = await InstructorCourseAsync();
        using var browser = site.Browser(userId, AppRoles.Instructor);
        var page = await browser.GetStringAsync("/instructor/announcements");

        var response = await browser.PostAsync("/instructor/announcements/create", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(page),
            ["courseId"] = courseId.ToString(),
            ["title"] = "",
            ["content"] = "Details typed for the students before the title.",
            ["isPinned"] = "true",
        }));
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("data-error-summary", html, StringComparison.Ordinal);
        Assert.Contains("Details typed for the students before the title.</textarea>", html, StringComparison.Ordinal);
        Assert.Matches("name=\"isPinned\" value=\"true\" checked", html);
    }
}
