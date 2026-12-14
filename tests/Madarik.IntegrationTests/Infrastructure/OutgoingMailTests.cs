using Madarik.Domain.Events;
using Madarik.Infrastructure.Email;
using Madarik.Infrastructure.Resilience;
using Madarik.IntegrationTests.TestDoubles;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using MimeKit;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>The SMTP sender against a recorded server: what it connects to, how, as whom, and what it sends. No mail leaves the machine.</summary>
public sealed class OutgoingMailTests
{
    private const string Secret = "smtp-key-that-must-never-be-logged";

    private static EmailOptions Brevo(int port = 587) => new()
    {
        Host = "smtp-relay.brevo.com",
        Port = port,
        User = "login@smtp-brevo.com",
        Password = Secret,
        FromAddress = "sender@example.com",
        FromName = "مدارك",
    };

    private sealed class Host(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "Madarik.WebUI";
        public string ContentRootPath { get; set; } = Path.Combine(Path.GetTempPath(), $"mail-{Guid.NewGuid():N}");
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static (MailKitEmailSenderService Sender, RecordingSmtp Smtp, RecordingLogger<MailKitEmailSenderService> Log) Build(
        EmailOptions? options = null, string environment = "Production")
    {
        var smtp = new RecordingSmtp();
        var log = new RecordingLogger<MailKitEmailSenderService>();
        var sender = new MailKitEmailSenderService(
            Options.Create(options ?? Brevo()), new Host(environment), new ExternalServiceCircuitBreaker(), log, TestClock.New(), smtp);
        return (sender, smtp, log);
    }

    [Fact]
    public async Task Port587_ConnectsWithStartTls_LogsIn_SendsAndDisconnects()
    {
        var (sender, smtp, _) = Build();

        await sender.SendEmailAsync("student@gmail.com", "Subject", "<p>Body</p>");

        Assert.Equal(("smtp-relay.brevo.com", 587, SecureSocketOptions.StartTls), smtp.Connected);
        Assert.Equal(("login@smtp-brevo.com", Secret), smtp.Credentials);
        Assert.Equal(["connect", "auth", "send", "disconnect"], smtp.Calls);
        Assert.Equal(1, smtp.Disposed);
    }

    [Fact]
    public async Task Port465_UsesTlsFromTheFirstByte()
    {
        var (sender, smtp, _) = Build(Brevo(port: 465));

        await sender.SendEmailAsync("student@gmail.com", "Subject", "<p>Body</p>");

        Assert.Equal(SecureSocketOptions.SslOnConnect, smtp.Connected?.Options);
    }

    [Fact]
    public async Task TheMessage_ComesFromTheConfiguredSender_WithTheArabicName_AndTheStableMessageId()
    {
        var (sender, smtp, _) = Build();

        await sender.SendEmailAsync("student@gmail.com", "أكّد بريدك", "<p dir=\"rtl\">مرحباً</p>", messageId: "row-1@madarik");

        var message = Assert.Single(smtp.Sent);
        var from = Assert.IsType<MailboxAddress>(Assert.Single(message.From));
        Assert.Equal(("مدارك", "sender@example.com"), (from.Name, from.Address));
        Assert.Equal("student@gmail.com", Assert.IsType<MailboxAddress>(Assert.Single(message.To)).Address);
        Assert.Equal("أكّد بريدك", message.Subject);
        Assert.Equal("row-1@madarik", message.MessageId);
        Assert.Contains("مرحباً", message.HtmlBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NeitherThePassword_NorTheRecipient_IsLogged()
    {
        var (sender, smtp, log) = Build();
        smtp.FailAt = step => step == "send" ? new IOException("relay closed the connection") : null;

        await sender.SendEmailAsync("first@gmail.com", "Subject", "<p>Body</p>").ContinueWith(_ => { }, TaskScheduler.Default);
        smtp.FailAt = _ => null;
        await sender.SendEmailAsync("second@gmail.com", "Subject", "<p>Body</p>");

        Assert.NotEmpty(log.Entries);
        Assert.All(log.Entries, e =>
        {
            Assert.DoesNotContain(Secret, e.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("@gmail.com", e.Message, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task AFailedConnection_Throws_SoTheOutboxRetries_AndTheConnectionIsDisposed()
    {
        var (sender, smtp, _) = Build();
        smtp.FailAt = step => step == "connect" ? new IOException("no route") : null;

        await Assert.ThrowsAsync<IOException>(() => sender.SendEmailAsync("student@gmail.com", "Subject", "<p>Body</p>"));

        Assert.Empty(smtp.Sent);
        Assert.Equal(1, smtp.Disposed);
    }

    [Fact]
    public async Task ARefusedRecipient_IsAPermanentFailure()
    {
        var (sender, smtp, _) = Build();
        smtp.FailAt = step => step == "send"
            ? new SmtpCommandException(SmtpErrorCode.RecipientNotAccepted, SmtpStatusCode.MailboxUnavailable, new MailboxAddress("", "student@gmail.com"), "550 no such user")
            : null;

        await Assert.ThrowsAsync<PermanentDeliveryException>(() => sender.SendEmailAsync("student@gmail.com", "Subject", "<p>Body</p>"));
    }

    [Fact]
    public async Task ACancelledSend_StopsBeforeTheServer()
    {
        var (sender, smtp, _) = Build();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sender.SendEmailAsync("student@gmail.com", "Subject", "<p>Body</p>", cancelled.Token));

        Assert.Empty(smtp.Sent);
    }

    [Fact]
    public async Task WithoutCredentials_InProduction_NothingIsSent_AndTheOutboxSeesAFailure()
    {
        var options = Brevo();
        options.Password = string.Empty;
        var (sender, smtp, _) = Build(options);

        await Assert.ThrowsAsync<InvalidOperationException>(() => sender.SendEmailAsync("student@gmail.com", "Subject", "<p>Body</p>"));

        Assert.Empty(smtp.Calls);
    }

    [Fact]
    public async Task WithoutCredentials_InDevelopment_TheMailGoesToTheDevMailbox_NotTheServer()
    {
        var options = Brevo();
        options.Password = string.Empty;
        var (sender, smtp, _) = Build(options, Environments.Development);

        await sender.SendEmailAsync("student@gmail.com", "Subject", "<p>Body</p>");

        Assert.Empty(smtp.Calls);
    }

    [Fact]
    public async Task DevelopmentMailCopyLog_DoesNotNameTheRecipientOrSubject()
    {
        var options = Brevo();
        options.Password = string.Empty;
        var (sender, _, log) = Build(options, Environments.Development);

        await sender.SendEmailAsync("sara.student@gmail.com", "Welcome Sara", "<p><a href=\"https://example.com/confirm?t=1\">Confirm</a></p>");

        Assert.Contains(log.Entries, e => e.Message.StartsWith("[DEV EMAIL] Saved: ", StringComparison.Ordinal));
        Assert.Contains(log.Entries, e => e.Message.StartsWith("[DEV EMAIL LINK] https://example.com/confirm ", StringComparison.Ordinal));
        Assert.All(log.Entries, e =>
        {
            Assert.DoesNotContain("sara.student", e.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("Welcome Sara", e.Message, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task DevMailCopy_LogLines_CarryNoAddress()
    {
        var options = Brevo();
        options.Password = string.Empty;
        var (sender, _, log) = Build(options, Environments.Development);
        const string link = "https://madarik.example/account/confirm-email-change?userId=0193a1b2-c3d4&amp;email=sara.new%40gmail.com&amp;code=SECRETTOKEN#top";

        await sender.SendEmailAsync("sara.student@gmail.com", "Subject", $"<p><a href=\"{link}\">Confirm</a></p>");

        var line = Assert.Single(log.Entries, e => e.Message.StartsWith("[DEV EMAIL LINK] ", StringComparison.Ordinal)).Message;
        Assert.StartsWith("[DEV EMAIL LINK] https://madarik.example/account/confirm-email-change ", line, StringComparison.Ordinal);
        foreach (var leaked in new[] { "?", "#", "userId", "0193a1b2", "sara.new", "%40", "SECRETTOKEN" })
            Assert.DoesNotContain(leaked, line, StringComparison.Ordinal);
    }

    [Fact]
    public void TheEmailSmtpSection_BindsAndValidatesAtStartup_WithThePasswordFromSecrets()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Email:Smtp:Host"] = "smtp-relay.brevo.com",
            ["Email:Smtp:Port"] = "587",
            ["Email:Smtp:User"] = "login@smtp-brevo.com",
            ["Email:Smtp:Password"] = Secret,
            ["Email:Smtp:FromAddress"] = "sender@example.com",
            ["Email:Smtp:FromName"] = "مدارك",
        }).Build();
        var services = new ServiceCollection();
        services.AddOptions<EmailOptions>().Bind(configuration.GetSection(EmailOptions.SectionName)).ValidateDataAnnotations();

        var bound = services.BuildServiceProvider().GetRequiredService<IOptions<EmailOptions>>().Value;

        Assert.Equal(("login@smtp-brevo.com", Secret, "مدارك"), (bound.User, bound.Password, bound.FromName));
    }

    [Fact]
    public void AnInvalidFromAddress_FailsValidation()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Email:Smtp:FromAddress"] = "not-an-address",
        }).Build();
        var services = new ServiceCollection();
        services.AddOptions<EmailOptions>().Bind(configuration.GetSection(EmailOptions.SectionName)).ValidateDataAnnotations();

        Assert.Throws<OptionsValidationException>(() => services.BuildServiceProvider().GetRequiredService<IOptions<EmailOptions>>().Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ConfirmAndResetTemplates_AreRightToLeftInArabic_AndCarryTheirLinks(bool isArabic)
    {
        foreach (var outbox in new[]
                 {
                     EmailTemplates.BuildEmailConfirmation("s@gmail.com", "سارة", "https://example.com/confirm?t=1", isArabic),
                     EmailTemplates.BuildPasswordResetEmail("s@gmail.com", "سارة", "https://example.com/reset?t=1", isArabic),
                 })
        {
            var mail = System.Text.Json.JsonSerializer.Deserialize<EmailRequestedDomainEvent>(outbox.ContentJson)!;
            Assert.Contains(isArabic ? "dir=\"rtl\"" : "dir=\"ltr\"", mail.HtmlBody, StringComparison.Ordinal);
            Assert.Contains("https://example.com/", mail.HtmlBody, StringComparison.Ordinal);
        }
    }
}
