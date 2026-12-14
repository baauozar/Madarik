using System.Net;
using System.Text.RegularExpressions;
using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Events;
using Madarik.Infrastructure.Resilience;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Madarik.Infrastructure.Email;

public sealed partial class MailKitEmailSenderService(
    IOptions<EmailOptions> emailOptions,
    IHostEnvironment environment,
    ExternalServiceCircuitBreaker circuitBreaker,
    ILogger<MailKitEmailSenderService> logger,
    TimeProvider clock,
    ISmtpTransportFactory transports) : IEmailSenderService
{
    private readonly EmailOptions _settings = emailOptions.Value;

    [GeneratedRegex(@"href=['""](?<url>https?://[^'""]+)['""]", RegexOptions.IgnoreCase)]
    private static partial Regex LinkRegex();

    /// <summary>Reserved domains (RFC 2606/6761) that receive no mail: test accounts are saved to /dev/mailbox instead of bouncing from Gmail.</summary>
    private static readonly string[] ReservedDomains = [".local", ".test", ".example", ".invalid", ".localhost"];

    private static bool IsReservedAddress(string email)
    {
        var at = email.LastIndexOf('@');
        var domain = at >= 0 ? email[(at + 1)..].Trim().ToLowerInvariant() : string.Empty;
        return ReservedDomains.Any(d => domain.EndsWith(d, StringComparison.Ordinal) || domain == d.TrimStart('.'));
    }

    public async Task SendEmailAsync(string toEmail, string subject, string htmlBody, CancellationToken ct = default, string? messageId = null)
    {
        if (IsReservedAddress(toEmail))
        {
            if (environment.IsDevelopment())
                await SaveDevelopmentEmailAsync(toEmail, subject, htmlBody, ct);
            else
                logger.LogWarning("Skipped an email to a reserved test domain."); // no address or subject: either can carry a name
            return;
        }

        if (string.IsNullOrWhiteSpace(_settings.User) || string.IsNullOrWhiteSpace(_settings.Password))
        {
            if (environment.IsDevelopment())
            {
                await SaveDevelopmentEmailAsync(toEmail, subject, htmlBody, ct);
                return;
            }

            // We throw an exception so the outbox records a failure and retries, instead of marking the message as sent when it was not
            throw new InvalidOperationException("SMTP credentials are not configured; the email was not sent.");
        }

        // A malformed address can never be delivered: refused before the breaker, and dead-lettered at once.
        if (!MailboxAddress.TryParse(toEmail, out var recipient) || !recipient.Address.Contains('@', StringComparison.Ordinal))
            throw new PermanentDeliveryException("The recipient address is not valid; the email was not sent.");

        // Circuit breaker: after 3 consecutive failures the circuit opens for 60 seconds to protect threads. A refused recipient is not an SMTP
        // failure: three mistyped sign-up addresses used to open it and hold every other mail, password resets included.
        await circuitBreaker.ExecuteAsync(async token =>
        {
            var message = new MimeMessage();
            // A relay (Brevo) logs in with its own account and sends as the verified FromAddress.
            message.From.Add(new MailboxAddress(_settings.FromName, _settings.FromAddress));
            message.To.Add(recipient);
            message.Subject = subject;
            if (!string.IsNullOrWhiteSpace(messageId))
                message.MessageId = messageId;
            message.Body = BuildBody(htmlBody);

            using var client = transports.Create();
            // Never plain text: StartTls fails the connection if the server does not offer TLS (Auto would fall back).
            var secureOption = _settings.Port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;

            await client.ConnectAsync(_settings.Host, _settings.Port, secureOption, token);
            await client.AuthenticateAsync(_settings.User, _settings.Password, token);
            try
            {
                await client.SendAsync(message, token);
            }
            catch (SmtpCommandException ex) when (IsPermanentRefusal(ex))
            {
                throw new PermanentDeliveryException($"The mail server refused the recipient ({ex.StatusCode}).", ex);
            }
            await client.DisconnectAsync(token);
        }, ct, isServiceFault: ex => ex is not PermanentDeliveryException);

        // No address, subject or credentials in the log: the Message-ID is enough to find the outbox row.
        logger.LogInformation("Email sent through {Host}:{Port} ({MessageId})", _settings.Host, _settings.Port, messageId); // no subject: it can carry a name or a course

        // In development we save a copy in /dev/mailbox even with real sending (to try the links without opening the mailbox)
        if (environment.IsDevelopment() && _settings.CopyToDevMailbox)
            await SaveDevelopmentEmailAsync(toEmail, subject, htmlBody, ct);
    }

    /// <summary>
    /// Only a 5xx refusal of the recipient is final. A 4xx one (450 mailbox busy, 451 try again later, 452 too many
    /// recipients: greylisting and relay rate limits, RFC 5321 §4.2.1) is an ordinary failure: the outbox retries it with
    /// backoff and it counts toward the circuit breaker.
    /// </summary>
    internal static bool IsPermanentRefusal(SmtpCommandException ex)
        => ex.ErrorCode == SmtpErrorCode.RecipientNotAccepted && (int)ex.StatusCode >= 500;

    /// <summary>
    /// A plain-text part read from the HTML (mail with HTML only scores worse with spam filters) and the HTML part, with
    /// the logo attached as a linked resource when the body shows cid:logo (multipart/related), so it shows in Gmail and
    /// every other client without a link to the site.
    /// </summary>
    internal static MimeEntity BuildBody(string htmlBody)
    {
        var builder = new BodyBuilder { HtmlBody = htmlBody, TextBody = PlainText(htmlBody) };
        if (htmlBody.Contains("cid:" + EmailTemplates.LogoContentId, StringComparison.Ordinal))
        {
            using var logo = EmailTemplates.OpenLogoPng();
            var resource = builder.LinkedResources.Add("logo.png", logo, new ContentType("image", "png"));
            resource.ContentId = EmailTemplates.LogoContentId;
        }
        return builder.ToMessageBody();
    }

    /// <summary>
    /// The words of an HTML email as plain text: the head and images are dropped, a link keeps its address after its
    /// words, and block ends become line breaks.
    /// </summary>
    internal static string PlainText(string htmlBody)
    {
        var text = HiddenParts().Replace(htmlBody, string.Empty);
        text = Anchor().Replace(text, m =>
        {
            var words = Tag().Replace(m.Groups["text"].Value, string.Empty).Trim();
            var url = m.Groups["url"].Value;
            return words.Length == 0 || WebUtility.HtmlDecode(words) == WebUtility.HtmlDecode(url) ? url : $"{words}: {url}";
        });
        text = BlockEnd().Replace(text, "\n");
        text = WebUtility.HtmlDecode(Tag().Replace(text, string.Empty)).Replace('\u00A0', ' ');
        var lines = text.Split('\n').Select(line => Spaces().Replace(line, " ").Trim());
        return BlankLines().Replace(string.Join('\n', lines), "\n\n").Trim() + "\n";
    }

    [GeneratedRegex(@"<(head|style|script)\b.*?</\1\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex HiddenParts();

    [GeneratedRegex(@"<a\b[^>]*href=['""](?<url>[^'""]+)['""][^>]*>(?<text>.*?)</a\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Anchor();

    [GeneratedRegex(@"<br\s*/?>|</(p|div|tr|h[1-6]|li|table)\s*>", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex BlockEnd();

    [GeneratedRegex(@"<[^>]+>", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Tag();

    [GeneratedRegex(@"[ \t\r]+", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\n{3,}", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex BlankLines();

    /// <summary>A browser does not resolve cid: links, so the saved copy carries the logo inline.</summary>
    private static string WithInlineLogo(string htmlBody)
    {
        if (!htmlBody.Contains("cid:" + EmailTemplates.LogoContentId, StringComparison.Ordinal))
            return htmlBody;
        using var logo = EmailTemplates.OpenLogoPng();
        using var buffer = new MemoryStream();
        logo.CopyTo(buffer);
        return htmlBody.Replace("cid:" + EmailTemplates.LogoContentId, "data:image/png;base64," + Convert.ToBase64String(buffer.ToArray()), StringComparison.Ordinal);
    }

    private async Task SaveDevelopmentEmailAsync(string toEmail, string subject, string htmlBody, CancellationToken ct)
    {
        var folder = Path.Combine(environment.ContentRootPath, "App_Data", "dev-emails");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, $"{clock.GetUtcNow():yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}.html");
        var document = $"<!doctype html><meta charset=\"utf-8\"><p><b>To:</b> {WebUtility.HtmlEncode(toEmail)}<br><b>Subject:</b> {WebUtility.HtmlEncode(subject)}</p><hr>{WithInlineLogo(htmlBody)}";
        await File.WriteAllTextAsync(file, document, ct);

        // The file has the recipient, subject and full links; the log lines do not: a link's query can carry the user id,
        // an email address and a token (email change), so only its path is logged. The full link is in the file and at /dev/mailbox.
        logger.LogWarning("[DEV EMAIL] Saved: {File}", file);
        foreach (var link in LinkRegex().Matches(htmlBody).Select(m => WebUtility.HtmlDecode(m.Groups["url"].Value)))
        {
            // GetLeftPart(Path) is safe only because LinkRegex matches http(s) links our app builds (no user:pw@): a mailto: or user-info link would keep the address.
            var path = Uri.TryCreate(link, UriKind.Absolute, out var uri) ? uri.GetLeftPart(UriPartial.Path) : "(unreadable link)";
            logger.LogWarning("[DEV EMAIL LINK] {Link} (full link in the saved file and at /dev/mailbox)", path);
        }
    }
}
