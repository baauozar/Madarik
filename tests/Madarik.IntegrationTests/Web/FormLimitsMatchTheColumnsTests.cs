using System.Collections.Concurrent;
using System.Net;
using System.Text.RegularExpressions;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// The admin forms written in raw markup (and some dialogs) had no maxlength: a 190-character section title passed the
/// browser and failed at SaveChanges on SQL Server. Each field listed here has a limit on the rendered page, and none is
/// above its column.
/// </summary>
public sealed class FormLimitsMatchTheColumnsTests(FormLimitsMatchTheColumnsTests.Site site) : IClassFixture<FormLimitsMatchTheColumnsTests.Site>
{
    /// <summary>An admin, an instructor with one course (a section with a lesson), and one article to edit.</summary>
    public sealed class Site : SignedInSite
    {
        private readonly ConcurrentDictionary<string, Task<string>> _pages = new();
        private Task<(string Admin, string Instructor, Guid CourseId, Guid PostId)>? _seed;

        public Task<string> PageAsync(string page) => _pages.GetOrAdd(page, RenderAsync);

        private async Task<string> RenderAsync(string page)
        {
            var (admin, instructor, courseId, postId) = await (_seed ??= SeedAsync());
            var (userId, role, url) = page switch
            {
                "blog-edit" => (admin, AppRoles.Admin, $"/admin/blog/edit/{postId}"),
                "blog-index" => (admin, AppRoles.Admin, "/admin/blog/index"),
                "categories" => (admin, AppRoles.Admin, "/admin/categories/index"),
                "testimonials" => (admin, AppRoles.Admin, "/admin/testimonials"),
                "curriculum" => (instructor, AppRoles.Instructor, $"/instructor/curriculum?courseId={courseId}"),
                _ => throw new ArgumentOutOfRangeException(nameof(page), page, null)
            };
            using var browser = Browser(userId, role);
            var response = await browser.GetAsync(url);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return await response.Content.ReadAsStringAsync();
        }

        private async Task<(string, string, Guid, Guid)> SeedAsync()
        {
            var admin = await CreateUserAsync();
            var instructor = await CreateInstructorWithProfileAsync();
            Guid courseId = default, postId = default;
            await WithDbAsync(async db =>
            {
                var profile = await db.InstructorProfiles.SingleAsync(p => p.ApplicationUserId == instructor);
                var category = new Category("Limits", "حدود", "limits");
                var course = new Course("Limits course", "دورة الحدود", "limits-course", "Valid description here.", "وصف صالح هنا.",
                    10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, profile.Id, false, 0, 60, CourseStatus.Draft);
                var section = new CourseSection(course.Id, "Saved section", "قسم محفوظ", 1);
                var post = new BlogPost("Saved post", "مقال محفوظ", "limits-post", "Excerpt", "مقتطف", "<p>x</p>", "<p>س</p>", "/c.jpg", category.Id, "Author");
                db.AddRange(category, course, section, new CourseLecture(section.Id, "Saved lesson", "درس محفوظ", "10:00", 1), post);
                await db.SaveChangesAsync();
                (courseId, postId) = (course.Id, post.Id);
            });
            return (admin, instructor, courseId, postId);
        }
    }

    /// <summary>Page, entity, posted field name, entity property, and the forms it is checked in (action contains; null: all).</summary>
    public static TheoryData<string, Type, string, string, string?> Fields()
    {
        var data = new TheoryData<string, Type, string, string, string?>();
        void Add(string page, Type entity, string? formAction, params (string Field, string Property)[] fields)
        {
            foreach (var (field, property) in fields)
                data.Add(page, entity, field, property, formAction);
        }

        (string, string)[] blog = [("titleEn", "TitleEn"), ("titleAr", "TitleAr"), ("excerptEn", "ExcerptEn"), ("excerptAr", "ExcerptAr"),
            ("contentHtmlEn", "ContentHtmlEn"), ("contentHtmlAr", "ContentHtmlAr"), ("coverImageUrl", "CoverImageUrl"), ("authorName", "AuthorName")];
        Add("blog-edit", typeof(BlogPost), null, blog);
        Add("blog-index", typeof(BlogPost), null, blog);
        Add("categories", typeof(Category), null, ("nameEn", "NameEn"), ("nameAr", "NameAr"), ("slug", "Slug"));
        Add("testimonials", typeof(Testimonial), null,
            ("studentNameEn", "StudentNameEn"), ("studentNameAr", "StudentNameAr"), ("quoteEn", "QuoteEn"), ("quoteAr", "QuoteAr"), ("avatarUrl", "AvatarUrl"));
        // The builder keeps one <template> per kind (Scripts/builder.js adds the Section. / Lecture. prefix when it opens a new one),
        // so each field is checked once, in its template. The section and lesson forms share the names "titleEn"/"titleAr" with the attachment form.
        Add("curriculum", typeof(CourseSection), "section", ("titleEn", "TitleEn"), ("titleAr", "TitleAr"));
        Add("curriculum", typeof(CourseLecture), "lecture", ("titleEn", "TitleEn"), ("titleAr", "TitleAr"));
        Add("curriculum", typeof(LectureAttachment), "attachment", ("titleEn", "TitleEn"), ("titleAr", "TitleAr"), ("fileUrl", "FileUrl"));
        Add("curriculum", typeof(CourseQuiz), "quiz", ("quizTitleEn", "TitleEn"), ("quizTitleAr", "TitleAr"));
        Add("curriculum", typeof(QuizQuestion), "quiz", ("questionTextEn", "QuestionTextEn"), ("questionTextAr", "QuestionTextAr"),
            ("optionA", "OptionA"), ("optionB", "OptionB"), ("optionC", "OptionC"), ("optionD", "OptionD"));
        Add("curriculum", typeof(CourseQuiz), "quizsettings", ("quizTitleEn", "TitleEn"), ("quizTitleAr", "TitleAr"));
        Add("curriculum", typeof(QuizQuestion), "question", ("questionTextEn", "QuestionTextEn"), ("questionTextAr", "QuestionTextAr"),
            ("optionA", "OptionA"), ("optionB", "OptionB"), ("optionC", "OptionC"), ("optionD", "OptionD"));
        return data;
    }

    [Theory]
    [MemberData(nameof(Fields))]
    public async Task EveryOccurrenceOfTheField_HasALimit_NotAboveTheColumn(string page, Type entity, string field, string property, string? formAction)
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase("limits").Options);
        var column = db.Model.FindEntityType(entity)!.FindProperty(property)!.GetMaxLength();
        Assert.NotNull(column);

        var html = await site.PageAsync(page);
        // The curriculum builder's forms live in <template id="tpl-...">; every other page has its forms in the markup.
        var forms = page == "curriculum"
            ? Regex.Matches(html, @"<template id=""tpl-(\w+)""[^>]*>(.*?)</template>", RegexOptions.Singleline)
                .Where(t => TemplateFor(formAction!) == t.Groups[1].Value)
                .Select(t => t.Groups[2].Value)
            : Regex.Matches(html, @"<form\b([^>]*)>(.*?)</form>", RegexOptions.Singleline)
                .Where(f => formAction is null || Regex.Match(f.Groups[1].Value, @"action=""([^""]*)""").Groups[1].Value.Contains(formAction, StringComparison.OrdinalIgnoreCase))
                .Select(f => f.Groups[2].Value);
        var name = Regex.Escape(field);
        var controls = forms.SelectMany(f => Regex.Matches(f, @"<(?:input|textarea)\b[^>]*\bname=""" + name + @"""[^>]*>").Select(m => m.Value)).ToList();

        Assert.True(controls.Count > 0, $"{field} not found on {page}" + (formAction is null ? "" : $" in a form posting to *{formAction}*"));
        Assert.All(controls, tag => Assert.True(Limit(tag) <= column, $"{page} {field}: {tag} (column {column})"));
    }

    private static string TemplateFor(string formAction) => formAction switch
    {
        "section" => "section",
        "lecture" => "lesson",
        "attachment" => "file",
        "question" => "question",
        "quizsettings" => "quizsettings",
        _ => "quiz"
    };

    // No limit counts as unlimited, so it fails the comparison.
    private static int Limit(string tag)
    {
        var match = Regex.Match(tag, @"maxlength=""(\d+)""");
        return match.Success ? int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : int.MaxValue;
    }
}
