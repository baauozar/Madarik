using System.Net;
using Madarik.Domain.Constants;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// The new-course form came with a price of 49.99, 120 minutes, a joke video as the promo link and the first category
/// already chosen: an instructor who missed one published made-up values. The form now starts empty.
/// </summary>
public sealed class FormsStartWithoutInventedValuesTests(SignedInSite site) : IClassFixture<SignedInSite>
{
    [Fact]
    public async Task NewCourseForm_StartsEmpty_WithNoCategoryChosen()
    {
        var en = RepoPaths.LoadResx("SharedResource.en.resx").GroupBy(e => e.Key).ToDictionary(g => g.Key, g => g.First().Value);
        var userId = await site.CreateInstructorWithProfileAsync();
        using var browser = site.Browser(userId, AppRoles.Instructor);

        var html = WebUtility.HtmlDecode(await browser.GetStringAsync("/instructor/courses/create?culture=en"));

        Assert.DoesNotContain("49.99", html, StringComparison.Ordinal);
        Assert.DoesNotContain("dQw4w9WgXcQ", html, StringComparison.Ordinal);
        Assert.Contains("name=\"Price\" type=\"number\" value=\"\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("name=\"TotalDurationMinutes\"", html, StringComparison.Ordinal);   // the length comes from the lessons
        Assert.Contains($"<option value=\"\" selected=\"selected\">{en["Dx_ChooseCategory"]}</option>", html, StringComparison.Ordinal);
    }
}
