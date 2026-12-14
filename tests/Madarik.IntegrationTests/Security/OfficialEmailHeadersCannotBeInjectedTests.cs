using Madarik.Application.Common.Options;
using Madarik.Application.Features.Mail;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Email;
using Microsoft.Extensions.Options;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// The composer's To and subject are mail headers: one bare address, one line, no direction
/// controls, no reserved test domain outside Development and the test host. Checked by the send's validator before
/// anything is stored or queued.
/// </summary>
public sealed class OfficialEmailHeadersCannotBeInjectedTests
{
    private static SendOfficialEmailCommandValidator Validator(bool allowReserved = false)
        => new(new MimeMailboxAddressCheck(), Options.Create(new OfficialMailOptions { AllowReservedRecipientDomains = allowReserved }));

    private static SendOfficialEmailCommand Send(string to = "partner@madrasa.org", string subject = "About your course",
        string body = "Hello, see you soon.", Guid? messageId = null)
        => new(to, subject, body, MailLanguage.English, MailDirection.LeftToRight, OutboxPriority.Normal, messageId, false, "token", null, true);

    private static IEnumerable<string> ErrorsFor(SendOfficialEmailCommand command, string property, bool allowReserved = false)
        => Validator(allowReserved).Validate(command).Errors.Where(e => e.PropertyName == property).Select(e => e.ErrorMessage);

    [Fact]
    public void AnOrdinaryDraft_IsValid()
        => Assert.True(Validator().Validate(Send()).IsValid);

    [Theory]
    [InlineData("About\r\nBcc: victim@madrasa.org")]
    [InlineData("About\nyour course")]
    [InlineData("About\ryour course")]
    [InlineData("About\tyour course")]
    [InlineData("About\u2028your course")]
    [InlineData("About\0your course")]
    public void ALineBreakTabOrControlCharacterInTheSubject_IsRefused(string subject)
        => Assert.NotEmpty(ErrorsFor(Send(subject: subject), nameof(SendOfficialEmailCommand.Subject)));

    [Theory]
    [InlineData("partner@madrasa.org\r\nBcc: victim@madrasa.org")]
    [InlineData("partner@madrasa.org\n")]
    [InlineData("partner@madrasa.org\t")]
    [InlineData("partner\t@madrasa.org")]
    public void ALineBreakOrTabInTheAddress_IsRefused(string to)
        => Assert.NotEmpty(ErrorsFor(Send(to: to), nameof(SendOfficialEmailCommand.To)));

    [Theory]
    [InlineData("Sara <sara@madrasa.org>")]
    [InlineData("\"Sara\" <sara@madrasa.org>")]
    [InlineData("<sara@madrasa.org>")]
    [InlineData("sara@madrasa.org, victim@madrasa.org")]
    [InlineData("sara@madrasa.org;victim@madrasa.org")]
    [InlineData("sara@madrasa.org (Sara)")]
    [InlineData("@route.org:sara@madrasa.org")]
    [InlineData("sara@madrasa.org victim@madrasa.org")]
    [InlineData("sara")]
    public void ADisplayNameListOrAnythingButOneBareAddress_IsRefused(string to)
        => Assert.Contains(ErrorsFor(Send(to: to), nameof(SendOfficialEmailCommand.To)), m => m.StartsWith("Enter one email address", StringComparison.Ordinal));

    [Theory]
    [InlineData("learner@madarik.test")]
    [InlineData("learner@site.invalid")]
    [InlineData("learner@example.com")]
    [InlineData("learner@mail.example.org")]
    [InlineData("learner@host.example")]
    [InlineData("learner@localhost.localhost")]
    public void AReservedTestAddress_IsRefused_ExceptInDevelopmentAndTheTestHost(string to)
    {
        Assert.Contains(ErrorsFor(Send(to: to), nameof(SendOfficialEmailCommand.To)), m => m.StartsWith("This is a reserved test address", StringComparison.Ordinal));
        Assert.Empty(ErrorsFor(Send(to: to), nameof(SendOfficialEmailCommand.To), allowReserved: true));
    }

    [Theory]
    [InlineData("partner@examples.org")]
    [InlineData("partner@myexample.com")]
    [InlineData("partner@testing.org")]
    public void ADomainThatOnlyLooksReserved_IsAccepted(string to)
        => Assert.Empty(ErrorsFor(Send(to: to), nameof(SendOfficialEmailCommand.To)));

    [Fact]
    public void DirectionControlsInTheSubjectOrBody_AreRefused()
    {
        var rlo = ((char)0x202E).ToString();
        Assert.NotEmpty(ErrorsFor(Send(subject: "Invoice " + rlo + "fdp.exe"), nameof(SendOfficialEmailCommand.Subject)));
        Assert.NotEmpty(ErrorsFor(Send(body: "Pay at " + rlo + "moc.live"), nameof(SendOfficialEmailCommand.Body)));
    }

    [Theory]
    [InlineData("[Pay](http://madarik.org)")]
    [InlineData("[Pay](javascript:alert(1))")]
    [InlineData("[Pay](data:text/html,x)")]
    public void ALinkThatIsNotHttpsOrMailto_IsRefused(string body)
        => Assert.NotEmpty(ErrorsFor(Send(body: body), nameof(SendOfficialEmailCommand.Body)));

    [Fact]
    public void TheSubjectAndBodyLimits_Hold()
    {
        Assert.NotEmpty(ErrorsFor(Send(subject: "Hi"), nameof(SendOfficialEmailCommand.Subject)));
        Assert.NotEmpty(ErrorsFor(Send(subject: new string('a', 151)), nameof(SendOfficialEmailCommand.Subject)));
        Assert.Empty(ErrorsFor(Send(subject: new string('a', 150)), nameof(SendOfficialEmailCommand.Subject)));
        Assert.NotEmpty(ErrorsFor(Send(body: new string('a', 5001)), nameof(SendOfficialEmailCommand.Body)));
        Assert.Empty(ErrorsFor(Send(body: new string('a', 5000)), nameof(SendOfficialEmailCommand.Body)));
    }

    /// <summary>
    /// SEC-03: the High outbox lane is for account security mail. A composed email, standalone or a
    /// reply, previewed or sent, is refused with any priority but Normal, so a burst of them cannot delay a reset link.
    /// </summary>
    [Fact]
    public void ComposedMail_CannotUseTheSecurityMailLane()
    {
        var high = Send() with { Priority = OutboxPriority.High };
        Assert.NotEmpty(ErrorsFor(high, nameof(SendOfficialEmailCommand.Priority)));
        Assert.NotEmpty(ErrorsFor(high with { ContactMessageId = Guid.NewGuid() }, nameof(SendOfficialEmailCommand.Priority)));
        Assert.NotEmpty(ErrorsFor(Send() with { Priority = (OutboxPriority)7 }, nameof(SendOfficialEmailCommand.Priority)));

        var preview = new PreviewOfficialEmailQueryValidator(new MimeMailboxAddressCheck(), Options.Create(new OfficialMailOptions()));
        var highPreview = new PreviewOfficialEmailQuery("partner@madrasa.org", "About your course", "Hello, see you soon.",
            MailLanguage.English, MailDirection.LeftToRight, OutboxPriority.High, null);
        Assert.Contains(preview.Validate(highPreview).Errors, e => e.PropertyName == nameof(PreviewOfficialEmailQuery.Priority));
        Assert.True(preview.Validate(highPreview with { Priority = OutboxPriority.Normal }).IsValid);
    }

    [Fact]
    public void AReply_IgnoresThePostedHeaders_AndHasTheReplyBodyLimits()
    {
        var messageId = Guid.NewGuid();
        // The server sets To and subject for a reply, so posted junk there is not even read.
        Assert.True(Validator().Validate(Send(to: "x\r\ny", subject: "", messageId: messageId)).IsValid);
        Assert.NotEmpty(ErrorsFor(Send(body: "a", messageId: messageId), nameof(SendOfficialEmailCommand.Body)));
        Assert.NotEmpty(ErrorsFor(Send(body: new string('a', 2001), messageId: messageId), nameof(SendOfficialEmailCommand.Body)));
        Assert.Empty(ErrorsFor(Send(body: new string('a', 2000), messageId: messageId), nameof(SendOfficialEmailCommand.Body)));
    }

    [Theory]
    [InlineData("Refund\r\nBcc: x@madrasa.org", "Re: Refund Bcc: x@madrasa.org")]
    [InlineData("", "Re: Your message")]
    public void AReplySubject_IsOneLineBuiltFromTheMessage(string original, string expected)
        => Assert.Equal(expected, OfficialEmailDrafts.ReplySubject(original, MailLanguage.English));

    [Fact]
    public void AReplySubject_IsCutToTheSubjectLimit()
        => Assert.Equal(150, OfficialEmailDrafts.ReplySubject(new string('a', 180), MailLanguage.English).Length);
}
