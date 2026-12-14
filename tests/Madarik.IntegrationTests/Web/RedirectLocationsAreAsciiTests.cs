using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Filters;
using Madarik.WebUI.Helpers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// Kestrel refuses non-ASCII in a Location header: switching the language on a page whose address held Arabic (an Arabic
/// course slug) threw "Invalid non-ASCII or control character in header". Every own-site redirect now goes through
/// <see cref="LocalUrl"/>, and <see cref="RedirectUrlsAreAsciiFilter"/> is the net for the ones that carry user or slug text.
/// </summary>
public sealed class RedirectLocationsAreAsciiTests(RedirectLocationsAreAsciiTests.Site site) : IClassFixture<RedirectLocationsAreAsciiTests.Site>
{
    public sealed class Site : TestSite, IAsyncLifetime
    {
        protected override void ConfigureSettings(IWebHostBuilder builder)
            => builder.UseSetting("App:PublicBaseUrl", "https://madarik.example");

        public async Task InitializeAsync()
        {
            using var scope = Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var category = new Category("Engineering", "هندسة", "engineering");
            var instructor = new InstructorProfile("Lina", "لينا", "Engineer", "مهندسة", "Summary", "ملخص", "Bio", "نبذة", null, "owner");
            db.AddRange(category, instructor);
            db.Add(new Course("Course 1", "دورة 1", "course-1", "A description that is long enough.", "وصف طويل بما يكفي لهذه الدورة.",
                10m, "/img/courses/course-placeholder-1.svg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id,
                false, 0, 60, CourseStatus.Published));
            await db.SaveChangesAsync();
        }

        Task IAsyncLifetime.DisposeAsync() => Task.CompletedTask;
    }

    private static bool IsAscii(string text) => text.All(c => c is >= ' ' and <= '~');

    [Theory]
    [InlineData("/courses/دورة-1", "/courses/%D8%AF%D9%88%D8%B1%D8%A9-1")]
    [InlineData("/courses?q=أساسيات&page=2", "/courses?q=%D8%A3%D8%B3%D8%A7%D8%B3%D9%8A%D8%A7%D8%AA&page=2")]
    [InlineData("/courses/a%D8%A8b", "/courses/a%D8%A8b")]                  // existing escapes stay as they are
    [InlineData("/blog/post#قسم", "/blog/post#%D9%82%D8%B3%D9%85")]
    [InlineData("/search?q=a b", "/search?q=a%20b")]
    [InlineData("/plain/path?x=1&y=2", "/plain/path?x=1&y=2")]
    public void Encode_PercentEncodesWhatIsNotPlainAscii_AndKeepsTheRest(string url, string expected)
    {
        Assert.Equal(expected, LocalUrl.Encode(url));
        Assert.Equal(expected, LocalUrl.Encode(expected)); // applying it twice changes nothing
    }

    [Theory]
    [InlineData("en")]
    [InlineData("ar")]
    public async Task SwitchingLanguage_OnAnArabicAddress_AnswersAnAsciiLocationThatLeadsBack(string culture)
    {
        using var client = site.Visitor();
        var returnUrl = Uri.EscapeDataString("/courses/دورة-1");

        var response = await client.GetAsync($"/culture/setculture?culture={culture}&returnUrl={returnUrl}");

        Assert.Equal(System.Net.HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.OriginalString;
        Assert.True(IsAscii(location), location);
        // English is the address with ?culture=en, Arabic the bare one.
        Assert.Equal(culture == "en" ? "/courses/%D8%AF%D9%88%D8%B1%D8%A9-1?culture=en" : "/courses/%D8%AF%D9%88%D8%B1%D8%A9-1", location);
        var back = await client.GetAsync(location);
        Assert.True((int)back.StatusCode < 400, $"{location} answered {(int)back.StatusCode}");
    }

    [Fact]
    public async Task TheCanonicalSlugRedirect_ToAnArabicSlug_IsAscii()
    {
        using var client = site.Visitor();

        var response = await client.GetAsync("/courses/course-1?culture=ar");

        Assert.Equal(System.Net.HttpStatusCode.MovedPermanently, response.StatusCode);
        var location = response.Headers.Location!.OriginalString;
        Assert.True(IsAscii(location), location);
        Assert.Contains("%D8%AF", location, StringComparison.Ordinal);
    }

    [Fact]
    public void TheResultFilter_EncodesLocalAndPlainRedirects_AndLeavesOtherResultsAlone()
    {
        var filter = new RedirectUrlsAreAsciiFilter();
        var local = new LocalRedirectResult("/courses/دورة-1");
        var plain = new RedirectResult("/blog/مقال");
        var ok = new OkResult();

        foreach (IActionResult result in new IActionResult[] { local, plain, ok })
        {
            var context = new Microsoft.AspNetCore.Mvc.Filters.ResultExecutingContext(
                new ActionContext(new Microsoft.AspNetCore.Http.DefaultHttpContext(), new Microsoft.AspNetCore.Routing.RouteData(), new Microsoft.AspNetCore.Mvc.Abstractions.ActionDescriptor()),
                [], result, new object());
            filter.OnResultExecuting(context);
        }

        Assert.Equal("/courses/%D8%AF%D9%88%D8%B1%D8%A9-1", local.Url);
        Assert.Equal("/blog/%D9%85%D9%82%D8%A7%D9%84", plain.Url);
    }
}
