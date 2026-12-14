using System.Text.Json;
using Madarik.Domain.Events;
using Madarik.Infrastructure.Email;
using MimeKit;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// The logo in the emails was a link to the site (https://host/img/icon-192.png). The site is not public, so Gmail
/// showed a broken image. Every email now shows &lt;img src="cid:logo"&gt; and the message carries the PNG as a linked
/// resource with that Content-ID.
/// </summary>
public sealed class EmailLogoTravelsInsideTheMessageTests
{
    public static TheoryData<string> Emails() => new()
    {
        Html(EmailTemplates.BuildEmailConfirmation("a@example.com", "Sara", "https://academy.test/confirm", true)),
        Html(EmailTemplates.BuildPasswordResetEmail("a@example.com", "Sara", "https://academy.test/reset", false)),
        Html(EmailTemplates.BuildCourseCompletedCertificateEmail("a@example.com", "Sara", "C#", "https://academy.test/verify/X", true)),
    };

    private static string Html(Madarik.Domain.Entities.OutboxMessage message)
        => JsonSerializer.Deserialize<EmailRequestedDomainEvent>(message.ContentJson)!.HtmlBody;

    [Theory]
    [MemberData(nameof(Emails))]
    public void EveryEmail_CarriesTheLogo_AsALinkedPng(string html)
    {
        Assert.Contains("src=\"cid:logo\" width=\"48\" height=\"48\" alt=\"مدارك\"", html, StringComparison.Ordinal);

        var body = MailKitEmailSenderService.BuildBody(html);

        var alternative = Assert.IsType<MultipartAlternative>(body);
        var related = Assert.Single(alternative.OfType<MultipartRelated>());
        var logo = related.OfType<MimePart>().Single(p => p.ContentId == EmailTemplates.LogoContentId);
        Assert.Equal("image/png", logo.ContentType.MimeType);
        using var bytes = new MemoryStream();
        logo.Content!.DecodeTo(bytes);
        Assert.InRange(bytes.Length, 500, 10_000);   // a real, small PNG
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, bytes.ToArray()[..4]);
    }

    [Theory]
    [MemberData(nameof(Emails))]
    public void EveryEmail_AlsoCarriesItsWords_AsPlainText(string html)
    {
        var alternative = Assert.IsType<MultipartAlternative>(MailKitEmailSenderService.BuildBody(html));
        var text = alternative.OfType<TextPart>().Single(p => p.IsPlain).Text;

        Assert.DoesNotContain("<", text, StringComparison.Ordinal);
        Assert.Contains("https://academy.test/", text, StringComparison.Ordinal);   // the action link survives
        Assert.True(text.Length > 80, text);
    }

    [Fact]
    public void ALinkKeepsItsWordsAndItsAddress()
        => Assert.Equal("Hello\nConfirm: https://a.test/x?a=1&b=2\n",
            MailKitEmailSenderService.PlainText("<head><style>p{}</style></head><p>Hello</p><a href=\"https://a.test/x?a=1&amp;b=2\">Confirm</a>"));

    [Fact]
    public void ABodyWithoutTheLogo_HasNoImagePart()
    {
        var alternative = Assert.IsType<MultipartAlternative>(MailKitEmailSenderService.BuildBody("<p>Hello</p>"));
        Assert.Empty(alternative.OfType<MultipartRelated>());
    }
}
