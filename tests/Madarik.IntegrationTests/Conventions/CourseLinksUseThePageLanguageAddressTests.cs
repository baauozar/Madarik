using System.Globalization;
using System.Text.RegularExpressions;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Formatting;
using Xunit;

namespace Madarik.IntegrationTests.Conventions;

/// <summary>
/// A course has two addresses (/courses/{SlugAr} for Arabic, /courses/{Slug}?culture=en for English). A link the site
/// wrote with the English slug on an Arabic page answered 301 to the other address, a slow extra hop on a phone. Every view
/// and controller builds course links with SeoLinks.CoursePath, which gives the page language's own canonical address.
/// </summary>
public sealed partial class CourseLinksUseThePageLanguageAddressTests
{
    [GeneratedRegex(@"href=""/courses/@|~/courses/|returnUrl=/courses/\{"
        + @"|asp-controller=""Courses""[^>]*asp-action=""Details""|asp-action=""Details""[^>]*asp-controller=""Courses"""
        + @"|Url\.Action\([^)]*""Details""\s*,\s*""Courses""")]
    private static partial Regex HandBuiltCourseLinkInView();

    // An interpolated "/courses/{...}" or "~/courses/{...}", or "/courses/" + slug (route attributes are plain strings, so they do not match).
    [GeneratedRegex(@"\$@?""~?/courses/\{|""/courses/""\s*\+|(Url\.Action|RedirectToAction)\([^)]*""Details""\s*,\s*""Courses""")]
    private static partial Regex HandBuiltCourseLinkInCode();

    [Fact]
    public void NoView_BuildsACourseLinkByHand()
    {
        var offenders = Directory.EnumerateFiles(RepoPaths.WebUi(), "*.cshtml", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => HandBuiltCourseLinkInView().IsMatch(File.ReadAllText(f)))
            .Select(f => Path.GetRelativePath(RepoPaths.Root, f))
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void NoController_BuildsACourseLinkByHand()
    {
        var controllers = Directory.EnumerateFiles(RepoPaths.WebUi("Controllers"), "*.cs", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateDirectories(RepoPaths.WebUi("Areas"))
                .Select(area => Path.Combine(area, "Controllers"))
                .Where(Directory.Exists)
                .SelectMany(dir => Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories)))
            .ToList();
        Assert.NotEmpty(controllers);

        var offenders = controllers
            .Where(f => HandBuiltCourseLinkInCode().IsMatch(File.ReadAllText(f)))
            .Select(f => Path.GetRelativePath(RepoPaths.Root, f))
            .ToList();

        Assert.Empty(offenders);
    }

    [Theory]
    [InlineData("<a href=\"~/courses/x\">")]
    [InlineData("<a asp-action=\"Details\"\n   asp-controller=\"Courses\" asp-route-slug=\"@c.Slug\">")]
    [InlineData("<a href=\"@Url.Action(\"Details\", \"Courses\", new { slug })\">")]
    public void TheViewRule_CatchesEveryHandBuiltForm(string markup)
        => Assert.Matches(HandBuiltCourseLinkInView(), markup);

    [Theory]
    [InlineData("return Redirect($\"/courses/{slug}\");")]
    [InlineData("return LocalRedirect($\"~/courses/{slug}\");")]
    [InlineData("var href = \"/courses/\" + slug;")]
    [InlineData("return RedirectToAction(\"Details\", \"Courses\", new { slug });")]
    public void TheCodeRule_CatchesEveryHandBuiltForm(string code)
        => Assert.Matches(HandBuiltCourseLinkInCode(), code);

    [Fact]
    public void TheCodeRule_IgnoresRouteAttributes()
        => Assert.DoesNotMatch(HandBuiltCourseLinkInCode(), "[HttpGet(\"/courses/{slug}\")]");

    [Fact]
    public void ACourseLinkOnAnArabicPage_IsTheArabicAddress_WhichNeverRedirects()
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new CultureInfo("ar");
        try
        {
            var path = SeoLinks.CoursePath("python-for-beginners", "بايثون-للمبتدئين");

            Assert.Equal(SeoLinks.ForCourse("python-for-beginners", "بايثون-للمبتدئين").Arabic, path);
            var requested = Uri.UnescapeDataString(path["/courses/".Length..]);
            Assert.Null(SeoLinks.CourseRedirectPath(requested, "python-for-beginners", "بايثون-للمبتدئين", queryCulture: null, isArabicPage: true));
            Assert.Null(SeoLinks.CourseRedirectPath(requested, "python-for-beginners", "بايثون-للمبتدئين", queryCulture: "ar", isArabicPage: true));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>On an English page the link is the English slug; CultureLinkTagHelper adds ?culture=en when the URL chose the language.</summary>
    [Fact]
    public void ACourseLinkOnAnEnglishPage_IsTheEnglishAddress_WhichNeverRedirects()
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new CultureInfo("en");
        try
        {
            var path = SeoLinks.CoursePath("python-for-beginners", "بايثون-للمبتدئين");

            Assert.Equal("/courses/python-for-beginners", path);
            Assert.Null(SeoLinks.CourseRedirectPath("python-for-beginners", "python-for-beginners", "بايثون-للمبتدئين", queryCulture: "en", isArabicPage: false));
            Assert.Null(SeoLinks.CourseRedirectPath("python-for-beginners", "python-for-beginners", "بايثون-للمبتدئين", queryCulture: null, isArabicPage: false));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }
}
