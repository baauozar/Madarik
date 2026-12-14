// Development mailbox: shows the messages saved in App_Data/dev-emails (account activation, password recovery...)
// Available only in the Development environment and from the same machine (localhost). In production it always returns 404.
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Events;
using Madarik.Infrastructure.Email;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Madarik.WebUI.Controllers;

[ApiExplorerSettings(IgnoreApi = true)]
[AllowAnonymous] // public pages; everything else requires sign-in (fallback policy)
public sealed partial class DevMailboxController(
    IWebHostEnvironment environment,
    IEmailSenderService emailSender,
    IOptions<EmailOptions> emailOptions,
    ILogger<DevMailboxController> logger) : MadarikControllerBase
{
    private bool IsLocalDevelopment()
    {
        var remote = HttpContext.Connection.RemoteIpAddress;
        return environment.IsDevelopment() && remote is not null && IPAddress.IsLoopback(remote);
    }

    [GeneratedRegex("<b>To:</b>\\s*(?<to>[^<]+)<br><b>Subject:</b>\\s*(?<subject>[^<]+)</p>")]
    private static partial Regex HeaderRegex();

    [GeneratedRegex("href=\"(?<url>https?://[^\"]+)\"")]
    private static partial Regex LinkRegex();

    [HttpGet("/dev/mailbox")]
    public IActionResult Index(string? test = null)
    {
        if (!IsLocalDevelopment())
            return NotFound();

        ViewData["TestEmailTo"] = emailOptions.Value.FromAddress;
        ViewData["TestEmailResult"] = test;

        var folder = Path.Combine(environment.ContentRootPath, "App_Data", "dev-emails");
        var items = Directory.Exists(folder)
            ? new DirectoryInfo(folder).GetFiles("*.html")
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Take(30)
                .Select(f =>
                {
                    var html = System.IO.File.ReadAllText(f.FullName);
                    var header = HeaderRegex().Match(html);
                    var links = LinkRegex().Matches(html).Select(m => WebUtility.HtmlDecode(m.Groups["url"].Value)).Distinct().ToList();
                    return new DevMailItem(
                        f.LastWriteTimeUtc,
                        WebUtility.HtmlDecode(header.Groups["to"].Value.Trim()),
                        WebUtility.HtmlDecode(header.Groups["subject"].Value.Trim()),
                        links);
                })
                .ToList()
            : [];

        return View(items);
    }

    /// <summary>
    /// Sends one real message through the configured SMTP relay straight away (not through the outbox), so a wrong key or
    /// sender shows up here at once. It goes to the From address: the owner's own mailbox.
    /// </summary>
    [HttpPost("/dev/mailbox/test")]
    public async Task<IActionResult> SendTest(CancellationToken ct)
    {
        if (!IsLocalDevelopment())
            return NotFound();

        var to = emailOptions.Value.FromAddress;
        // Development on loopback only, so the link may come from the request.
        var siteUrl = Url.Action("Index", "Home", null, Request.Scheme) ?? "https://localhost:7150/";
        var outbox = EmailTemplates.BuildGenericNotificationEmail(
            to,
            subject: "رسالة تجريبية من مَدارِك",
            eyebrow: "اختبار البريد",
            heading: "وصل البريد بنجاح",
            bodyText: "هذه رسالة تجريبية أُرسلت من بيئة التطوير للتأكد من إعدادات خادم البريد.",
            ctaLabel: "فتح الموقع",
            ctaUrl: siteUrl,
            isArabic: true);
        var mail = JsonSerializer.Deserialize<EmailRequestedDomainEvent>(outbox.ContentJson)!;

        try
        {
            await emailSender.SendEmailAsync(mail.ToEmail, mail.Subject, mail.HtmlBody, ct);
            return RedirectToAction(nameof(Index), new { test = "sent" });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Test email failed");
            return RedirectToAction(nameof(Index), new { test = "failed" });
        }
    }
}

public sealed record DevMailItem(DateTime SentAtUtc, string To, string Subject, System.Collections.Generic.IReadOnlyList<string> Links);
