using Madarik.Application.Common.Options;
using Madarik.Application.Features.Classroom.Commands;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>The attachment download link used to redirect to any https URL an instructor typed, so it worked as a phishing link.</summary>
public sealed class AttachmentHostPolicyTests
{
    private static readonly string[] Hosts = new ClassroomOptions().AllowedAttachmentHosts;

    [Theory]
    [InlineData("https://drive.google.com/file/d/abc/view", true)]
    [InlineData("https://gist.github.com/user/1", true)]                 // subdomain of an approved host
    [InlineData("https://www.dropbox.com/s/abc/file.pdf", false)]       // shared links can serve any file
    [InlineData("https://raw.githubusercontent.com/user/repo/main/a.html", false)]
    [InlineData("https://1drv.ms/b/s!abc", false)]
    [InlineData("https://madarik.example/uploads/a.pdf", true)]          // this site
    [InlineData("https://evil.example/login", false)]
    [InlineData("https://sites.google.com/view/fake-login", false)]      // google.com itself is not approved
    [InlineData("https://github.com.evil.example/x", false)]
    [InlineData("http://drive.google.com/file/d/abc", false)]            // not https
    [InlineData("javascript:alert(1)", false)]
    public void OnlyApprovedHostsAreAllowed(string url, bool allowed)
        => Assert.Equal(allowed, AttachmentHostPolicy.IsAllowed(url, Hosts, "madarik.example"));
}
