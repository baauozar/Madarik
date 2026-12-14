using System.Net;
using System.Security.Claims;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.Infrastructure.Repositories;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>The course page matches its catalog card, and previewing an unpublished course does not show an enrol button that leads to a 404.</summary>
public sealed class CoursePageConsistencyTests(SignedInSite site) : IClassFixture<SignedInSite>
{
    [Fact]
    public async Task ReviewCount_IsTheSameOnListAndCoursePage()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"Reviews_{Guid.NewGuid():N}").Options);
        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructor = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", "/a.jpg", "inst");
        var course = new Course("Programming Basics", "أساسيات البرمجة", "basics", "Start programming from zero.", "مقدمة في البرمجة للمبتدئين.",
            10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published);
        db.AddRange(category, instructor, course,
            new CourseReview(course.Id, "A", "", "Great course", 5, "a"),
            new CourseReview(course.Id, "B", "", "Good course", 4, "b"),
            new CourseReview(course.Id, "C", "", "Fine course", 3, "c"));
        course.SetReviewsCount(3);
        await db.SaveChangesAsync();
        var repository = new CourseReadRepository(db, new ServiceCollection().AddHybridCache().Services.BuildServiceProvider().GetRequiredService<HybridCache>());

        var card = (await repository.GetCatalogPagedAsync(null, null, 1, 10)).Courses.Single();
        var page = (await repository.GetBySlugAsync("basics"))!;

        Assert.Equal(3, card.ReviewsCount);
        Assert.Equal(card.ReviewsCount, page.ReviewsCount);
    }

    private async Task<(Guid Id, string Slug)> SeedCourseAsync(CourseStatus status, int storedReviewCount = 0, int reviewRows = 0)
    {
        var slug = $"consistency-{Guid.NewGuid():N}";
        var category = new Category($"Cat {slug}", "تصنيف", $"cat-{slug}");
        var instructor = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", "/a.jpg", $"owner-{slug}");
        var course = new Course("Consistent Data", "بيانات متسقة", slug, "Pipelines and warehouses at scale.", "خطوط البيانات والمستودعات.",
            10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, status);
        course.SetReviewsCount(storedReviewCount);
        await site.WithDbAsync(db =>
        {
            db.AddRange(category, instructor, course);
            for (var i = 0; i < reviewRows; i++)
                db.Add(new CourseReview(course.Id, $"Reader {i}", "", "A useful course", 5, $"reader-{slug}-{i}"));
            return db.SaveChangesAsync();
        });
        return (course.Id, slug);
    }

    /// <summary>The course page prints the stored counter, as the catalogue card does, never a second count of its own.</summary>
    [Fact]
    public async Task CoursePage_PrintsTheStoredReviewCounter_NotACountOfItsOwn()
    {
        var (_, slug) = await SeedCourseAsync(CourseStatus.Published, storedReviewCount: 4, reviewRows: 3);
        using var visitor = site.Visitor();

        var response = await visitor.GetAsync($"/courses/{slug}?culture=en");
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("4 reviews", html, StringComparison.Ordinal);
        Assert.DoesNotContain("3 reviews", html, StringComparison.Ordinal);
    }

    private static ClaimsPrincipal SignedIn(params string[] roles) => new(new ClaimsIdentity(
        roles.Select(r => new Claim(ClaimTypes.Role, r)).Append(new Claim(ClaimTypes.NameIdentifier, "u")), "test"));

    [Theory]
    [InlineData(CourseStatus.Draft)]
    [InlineData(CourseStatus.PendingReview)]
    [InlineData(CourseStatus.Archived)]
    public async Task UnpublishedCoursePreview_ShowsNoEnrollButton(CourseStatus status)
    {
        Assert.True(CourseEnrollButton.IsPreview(status));
        Assert.False(CourseEnrollButton.IsShown(status, SignedIn(AppRoles.Admin)));
        Assert.False(CourseEnrollButton.IsShown(status, SignedIn(AppRoles.Instructor)));

        var (courseId, slug) = await SeedCourseAsync(status);
        using var admin = site.Browser(await site.CreateUserAsync(), AppRoles.Admin);

        var response = await admin.GetAsync($"/courses/{slug}?culture=en");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("data-course-preview", html, StringComparison.Ordinal);
        Assert.DoesNotContain($"/checkout/{courseId}", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("/account/login?returnUrl=/courses/", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PublishedCourse_ShowsEnrollToVisitorsStudentsAndAdmins_NotToInstructorOnlyAccounts()
    {
        Assert.True(CourseEnrollButton.IsShown(CourseStatus.Published, new ClaimsPrincipal(new ClaimsIdentity())));
        Assert.True(CourseEnrollButton.IsShown(CourseStatus.Published, SignedIn(AppRoles.Student)));
        Assert.True(CourseEnrollButton.IsShown(CourseStatus.Published, SignedIn(AppRoles.Admin)));
        Assert.False(CourseEnrollButton.IsShown(CourseStatus.Published, SignedIn(AppRoles.Instructor)));

        // The same page, published: the admin gets the checkout link and no preview notice.
        var (courseId, slug) = await SeedCourseAsync(CourseStatus.Published);
        using var admin = site.Browser(await site.CreateUserAsync(), AppRoles.Admin);

        var html = await admin.GetStringAsync($"/courses/{slug}?culture=en");

        Assert.Contains($"/checkout/{courseId}", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("data-course-preview", html, StringComparison.Ordinal);
    }
}
