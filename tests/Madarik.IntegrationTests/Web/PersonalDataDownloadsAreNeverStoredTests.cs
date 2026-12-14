using System.Net;
using Madarik.Domain.Constants;
using Madarik.IntegrationTests.TestDoubles;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// A student's data export and notes export are personal files: the response says "no-store", so neither the browser's
/// disk cache nor a shared proxy keeps a copy after the download (a shared computer would otherwise hand it to the next user).
/// </summary>
public sealed class PersonalDataDownloadsAreNeverStoredTests(SignedInSite site) : IClassFixture<SignedInSite>
{
    [Theory]
    [InlineData("/student/profile/export-data")]
    [InlineData("/student/notes/export-markdown")]
    public async Task APersonalDownload_IsSentWithNoStore(string path)
    {
        var student = await site.CreateUserAsync("Sara Haddad", "سارة حداد");

        var response = await site.BrowserWithAccountClaims(student, AppRoles.Student).GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore == true, $"Cache-Control: {response.Headers.CacheControl}");
    }
}
