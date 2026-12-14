using System.Text.Json;
using System.Text.RegularExpressions;
using Madarik.Domain.Events;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>Names and titles typed by users must never reach the email HTML as they are.</summary>
public sealed class EmailTemplateEncodingTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CertificateEmail_SubjectIsPlainText_BodyIsEncoded(bool isArabic)
    {
        const string title = "أساسيات C# & .NET <10>";

        var message = EmailTemplates.BuildCourseCompletedCertificateEmail(
            "student@example.com", "سارة", title, "https://academy.test/verify/ABC", isArabic);

        var evt = JsonSerializer.Deserialize<EmailRequestedDomainEvent>(message.ContentJson)!;

        Assert.Contains(title, evt.Subject);
        Assert.DoesNotContain("&#x", evt.Subject);
        Assert.DoesNotContain("&amp;", evt.Subject);
        Assert.DoesNotContain("<10>", evt.HtmlBody);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Emails_FollowTheDesignSystem(bool isArabic)
    {
        var message = EmailTemplates.BuildPasswordResetEmail("student@example.com", "سارة", "https://academy.test/reset?t=1", isArabic);
        var html = JsonSerializer.Deserialize<EmailRequestedDomainEvent>(message.ContentJson)!.HtmlBody;

        // no text under 14px, corners of 6 or 12 only, no shadow, and the «مدارك» logo with no diacritics; the orbit image is
        // attached to the message (cid:logo), never a link to the site, which a mailbox cannot reach while the site is not public.
        var sizes = Regex.Matches(html, @"font-size:(\d+)px").Select(m => int.Parse(m.Groups[1].Value));
        Assert.All(sizes, size => Assert.True(size >= 14, $"font-size {size}px"));
        var radii = Regex.Matches(html, @"border-radius:(\d+)px").Select(m => int.Parse(m.Groups[1].Value));
        Assert.All(radii, r => Assert.Contains(r, new[] { 6, 12 }));
        Assert.DoesNotContain("box-shadow", html);
        Assert.Contains(">مدارك<", html);
        Assert.Matches("<img src=\"cid:logo\" width=\"48\" height=\"48\" alt=\"مدارك\"", html);
        Assert.DoesNotContain("academy.test/img", html);
        if (isArabic)
        {
            Assert.DoesNotContain("letter-spacing", html);
            Assert.DoesNotContain("uppercase", html);
        }
    }
}
