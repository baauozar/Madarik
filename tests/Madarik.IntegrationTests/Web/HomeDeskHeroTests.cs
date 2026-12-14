using System.Text.RegularExpressions;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// The home hero is a photo of a desk (frame 0 of the scroll story). The photo decides the layout (no shift), the system-theme image
/// is the LCP (eager, sized, versioned) and the other theme's photo is a hidden CSS background, never an image. The Courses section sits in the story's
/// wrapper, directly under the hero, once.
/// </summary>
public sealed partial class HomeDeskHeroTests(HomeDeskHeroTests.Site site) : IClassFixture<HomeDeskHeroTests.Site>
{
    public sealed class Site : TestSite
    {
        protected override void ConfigureSettings(IWebHostBuilder builder) => builder.UseSetting("App:PublicBaseUrl", "https://madarik.example");
    }

    [GeneratedRegex("<img\\b[^>]*class=\"world__img [^\"]*\"[^>]*>")]
    private static partial Regex DeskImage();

    [GeneratedRegex("srcset=\"(/img/hero/[^\"]+)\"")]
    private static partial Regex SrcSet();

    [Theory]
    [InlineData("ar")]
    [InlineData("en")]
    public async Task TheDesk_HasOneEagerVersionedPhoto_AndTheOtherThemeIsNeverAnImage(string culture)
    {
        using var client = site.Visitor();
        var html = await client.GetStringAsync($"/?culture={culture}");

        Assert.Single(Regex.Matches(html, "data-desk-story"));

        // One <img>: the system theme's photo, the LCP. The saved-theme overrides are spans with a CSS background (home.css),
        // fetched only when shown: without script loading="lazy" is ignored, and a lazy <img> of the other theme was fetched.
        var img = Assert.Single(DeskImage().Matches(html)).Value;
        Assert.Contains("world__img--system", img);
        Assert.Contains("width=\"2000\"", img);
        Assert.Contains("height=\"1125\"", img);
        Assert.Contains("alt=\"\"", img);
        Assert.Matches("src=\"/img/hero/desk-light\\.webp\\?v=[^\"]+\"", img);
        Assert.DoesNotContain("loading=\"lazy\"", img);
        Assert.Contains("fetchpriority=\"high\"", img);
        Assert.Contains("<span class=\"world__img world__img--light\"></span>", html);
        Assert.Contains("<span class=\"world__img world__img--dark\"></span>", html);

        // Every srcset entry (img and source) carries its ?v= hash, or the file could not be served as immutable.
        var sets = SrcSet().Matches(html).Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(4, sets.Count);
        Assert.Equal(2, sets.Count(set => Regex.IsMatch(set, "^/img/hero/desk-(light|dark)\\.webp\\?v=\\S+ 2000w$")));
        Assert.Equal(2, sets.Count(set => Regex.IsMatch(set, "^/img/hero/desk-(light|dark)-phone\\.webp\\?v=\\S+ 780w$")));
    }

    [Fact]
    public async Task APortraitPhone_GetsTheCropOfItsOwnTheme_BeforeTheFullPhoto()
    {
        using var client = site.Visitor();
        var html = await client.GetStringAsync("/?culture=ar");

        var picture = Regex.Match(html, "<picture>.*?</picture>", RegexOptions.Singleline).Value;
        var sources = Regex.Matches(picture, "<source [^>]*>").Select(m => m.Value).ToList();
        Assert.Equal(3, sources.Count);
        // The phone crops come first (the first matching source wins), each for one theme, then the dark full photo.
        Assert.Contains("media=\"(max-width: 640px) and (max-aspect-ratio: 2/3) and (prefers-color-scheme: dark)\"", sources[0]);
        Assert.Contains("desk-dark-phone.webp", sources[0]);
        Assert.Contains("media=\"(max-width: 640px) and (max-aspect-ratio: 2/3)\"", sources[1]);
        Assert.Contains("desk-light-phone.webp", sources[1]);
        Assert.Contains("desk-dark.webp", sources[2]);
    }

    [Fact]
    public async Task TheHero_NoLongerCarriesTheThreeDimensionalScene()
    {
        using var client = site.Visitor();
        var html = await client.GetStringAsync("/?culture=en");

        Assert.DoesNotContain("hero-scene", html);
        Assert.DoesNotContain("data-hero-scene", html);
        Assert.DoesNotContain("notebook-", html);
        Assert.DoesNotContain("three.js", html, StringComparison.OrdinalIgnoreCase);
        // The ink word is artwork: hidden from assistive technology, the real h1 carries the name. Its accessible name is its
        // visible text (no aria-label: a different label fails WCAG 2.5.3, label in name).
        Assert.Matches("<svg class=\"ink-svg\"[^>]*aria-hidden=\"true\"", html);
        var h1 = Assert.Single(Regex.Matches(html, "<h1\\b[^>]*>")).Value;
        Assert.Contains("class=\"intro__title", h1);
        Assert.DoesNotContain("aria-label", h1);
    }

    [Fact]
    public async Task TheCoursesSection_IsInsideTheStory_OnceWithItsCards()
    {
        using var client = site.Visitor();
        var html = await client.GetStringAsync("/?culture=en");

        Assert.Single(Regex.Matches(html, "id=\"courses\""));
        var story = Regex.Match(html, "<div class=\"desk-story\" data-desk-story[^>]*>.*?<section class=\"inside ", RegexOptions.Singleline).Value;
        Assert.Contains("id=\"courses\"", story);
        // The test site has no featured courses: the section then says so, in the same place (the cards are the _CourseCard partial).
        Assert.Contains("No courses are published yet", story);
        Assert.Contains("id=\"courses-h\"", story);
    }

    [Fact]
    public async Task AFeaturedCourse_IsACourseCardInAListItemOfTheCoursesList()
    {
        // Its own site: the fixture's site has no courses, and the popular list is cached once read.
        await using var seeded = new SignedInSite();
        var instructor = await seeded.CreateInstructorWithProfileAsync();
        await seeded.WithDbAsync(async db =>
        {
            var profile = await db.InstructorProfiles.SingleAsync(p => p.ApplicationUserId == instructor);
            var category = new Category("Data", "بيانات", "desk-data");
            var course = new Course("Featured on the desk", "دورة على المكتب", "featured-on-the-desk", "Valid description here.", "وصف صالح هنا.",
                10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, profile.Id, isPopular: true, status: CourseStatus.Published);
            db.AddRange(category, course);
            await db.SaveChangesAsync();
        });
        using var client = seeded.Visitor();
        var html = await client.GetStringAsync("/?culture=en");

        // desk.js reads exactly this shape: section[data-courses] > ul.courses > li > .course-card (one leaf per li).
        var section = Regex.Match(html, "<section [^>]*data-courses[^>]*>.*?</section>", RegexOptions.Singleline).Value;
        var list = Regex.Match(section, "<ul class=\"courses\">(.*)</ul>", RegexOptions.Singleline);
        Assert.True(list.Success, "no ul.courses in the Courses section");
        var items = Regex.Matches(list.Groups[1].Value, "<li\\b[^>]*>(.*?)</li>", RegexOptions.Singleline);
        var item = Assert.Single(items);
        Assert.Matches("class=\"[^\"]*\\bcourse-card\\b", item.Groups[1].Value);
        Assert.Contains("Featured on the desk", item.Groups[1].Value);
    }

    [Fact]
    public async Task TheLessonSheet_StillRendersUnderTheCourses()
    {
        using var client = site.Visitor();
        var html = await client.GetStringAsync("/?culture=en");

        Assert.Contains("data-sheet", html);
        Assert.Equal(3, Regex.Matches(html, "<li class=\"sheet__note").Count);
        Assert.Contains("id=\"inside\"", html);
        var steps = Regex.Match(html, "<ol class=\"inside__steps\">.*?</ol>", RegexOptions.Singleline).Value;
        Assert.Equal(3, Regex.Matches(steps, "<li>").Count);
    }
}
