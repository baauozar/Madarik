using System.Text.RegularExpressions;
using Madarik.Domain.Constants;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// The snapshot export became a POST; a form with a literal action gets no automatic antiforgery token, so the button
/// was refused on every click. The rendered form must post through.
/// </summary>
public sealed class AdminSnapshotExportTests
{
    [Fact]
    public async Task TheExportButton_PostsItsTokenAndDownloadsTheSnapshot()
    {
        await using var site = new SignedInSite();
        using var admin = site.Browser(await site.CreateUserAsync(), AppRoles.Admin);

        var html = await admin.GetStringAsync("/admin/auditandfinance");
        var form = Regex.Match(html, "<form[^>]*action=\"/admin/maintenance/export-snapshot\"[^>]*>(.*?)</form>", RegexOptions.Singleline);
        Assert.True(form.Success, "no snapshot export form on the page");

        using var response = await admin.PostAsync("/admin/maintenance/export-snapshot", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = SignedInSite.AntiforgeryToken(form.Groups[1].Value),
        }));

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
    }
}
