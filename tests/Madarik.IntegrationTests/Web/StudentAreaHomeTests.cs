using Madarik.Domain.Constants;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>/admin and /instructor open their dashboards; /student answered 404 until it got the same.</summary>
public sealed class StudentAreaHomeTests(SignedInSite site) : IClassFixture<SignedInSite>
{
    [Fact]
    public async Task TheStudentAreaRoot_OpensTheDashboard()
    {
        var student = await site.CreateUserAsync("Student", "طالب");
        using var browser = site.Browser(student, AppRoles.Student);

        var root = await browser.GetAsync("/student");
        var dashboard = await browser.GetStringAsync("/student/dashboard");

        Assert.Equal(System.Net.HttpStatusCode.OK, root.StatusCode);
        Assert.Equal(PageTitle(dashboard), PageTitle(await root.Content.ReadAsStringAsync()));
    }

    private static string PageTitle(string html)
        => System.Text.RegularExpressions.Regex.Match(html, "<title>(.*?)</title>").Groups[1].Value;
}
