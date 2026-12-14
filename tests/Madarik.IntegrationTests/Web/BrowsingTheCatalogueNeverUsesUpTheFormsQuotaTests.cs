using System.Net;
using Madarik.Domain.Constants;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// Every catalogue page asks /saved-courses/ids after load. That read must not draw on the "forms" quota, or a student
/// who browses for a minute can no longer save, enrol or complete a lesson.
/// </summary>
public sealed class BrowsingTheCatalogueNeverUsesUpTheFormsQuotaTests(SignedInSite site) : IClassFixture<SignedInSite>
{
    [Fact]
    public async Task ManySavedStateReads_LeaveTheFormsQuotaForARealPost()
    {
        using var browser = site.BrowserWithAccountClaims(await site.CreateUserAsync("Sara", "سارة"), AppRoles.Student);

        for (var i = 0; i < 25; i++)
        {
            var read = await browser.GetAsync("/saved-courses/ids");
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        }

        var page = await browser.GetStringAsync("/courses");
        var post = await browser.PostAsync($"/saved-courses/{Guid.NewGuid()}/remove", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(page),
        }));

        Assert.NotEqual(HttpStatusCode.TooManyRequests, post.StatusCode);
    }
}
