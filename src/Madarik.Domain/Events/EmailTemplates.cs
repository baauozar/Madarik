using System.Net;
using System.Text.Encodings.Web;
using System.Text.Json;
using Madarik.Domain.Common;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;

namespace Madarik.Domain.Events;

/// <summary>The payload of an email message in the outbox. Its time is OutboxMessage.OccurredOnUtc (stamped by the interceptor with the TimeProvider).</summary>
public sealed record EmailRequestedDomainEvent(
    string ToEmail,
    string Subject,
    string HtmlBody);

public static class EmailTemplates
{
    /// <summary>
    /// The Content-ID of the logo. Every email shows it as &lt;img src="cid:logo"&gt; and the sender attaches
    /// Events/EmailAssets/logo.png (96x96, shown at 48x48) under that id: a link to the site does not load in a mailbox
    /// while the site is not public, and Gmail shows neither SVG nor data: images.
    /// </summary>
    public const string LogoContentId = "logo";

    /// <summary>The logo PNG embedded in this assembly.</summary>
    public static Stream OpenLogoPng()
        => typeof(EmailTemplates).Assembly.GetManifestResourceStream("Madarik.Email.logo.png")
           ?? throw new InvalidOperationException("The email logo resource is missing.");

    /// <summary>The link lifetime in words for the confirmation email, with the Arabic counted-noun rule.</summary>
    public static (string En, string Ar) LinkLifetimeText(int hours) => ArabicCount.HoursAfterPreposition(hours);

    public static OutboxMessage BuildEmailConfirmation(string toEmail, string fullName, string confirmUrl, bool isArabic)
    {
        var safeName = HtmlEncoder.Default.Encode(fullName);
        var safeUrl = HtmlEncoder.Default.Encode(confirmUrl);

        var lifetime = LinkLifetimeText((int)AccountLinkRules.Lifetime.TotalHours);

        var subject = isArabic
            ? "أكّد بريدك لتفعيل حسابك في مَدارِك"
            : "Confirm your email to activate your Madarik account";

        var htmlBody = RenderEditorialEmailLayout(
            isArabic: isArabic,
            eyebrow: isArabic ? "تفعيل الحساب" : "Account activation",
            heading: isArabic ? $"أهلاً {safeName}، بقيت خطوة واحدة" : $"Hi {safeName}, one step left",
            leadParagraph: isArabic
                ? "أنشأتَ حساباً في مَدارِك بهذا البريد. اضغط الزر لتأكيده، ثم سجّل الدخول والتحق بالدورات."
                : "You created a Madarik account with this email. Press the button to confirm it. Then you can sign in and enroll in courses.",
            ctaLabel: isArabic ? "تأكيد البريد" : "Confirm email",
            ctaUrl: safeUrl,
            securityNote: isArabic
                ? $"الرابط صالح لمدة {lifetime.Ar}. إن لم تنشئ هذا الحساب فتجاهل الرسالة. لن يُفعَّل شيء بدون الضغط على الزر."
                : $"The link works for {lifetime.En}. If you did not create this account, ignore this email. Nothing is activated unless the button is pressed.");

        var evt = new EmailRequestedDomainEvent(toEmail, subject, htmlBody);
        return new OutboxMessage(nameof(EmailRequestedDomainEvent), JsonSerializer.Serialize(evt), OutboxPriority.High, toEmail);
    }

    public static OutboxMessage BuildPasswordResetEmail(string toEmail, string fullName, string resetUrl, bool isArabic)
    {
        var safeName = HtmlEncoder.Default.Encode(fullName);
        var safeUrl = HtmlEncoder.Default.Encode(resetUrl);

        var subject = isArabic
            ? "رابط تعيين كلمة مرور جديدة لحسابك في مَدارِك"
            : "Your link to set a new Madarik password";

        var htmlBody = RenderEditorialEmailLayout(
            isArabic: isArabic,
            eyebrow: isArabic ? "أمان الحساب" : "Account security",
            heading: isArabic ? $"أهلاً {safeName}، هذا رابط كلمة المرور الجديدة" : $"Hi {safeName}, here is your password link",
            leadParagraph: isArabic
                ? "طُلب تعيين كلمة مرور جديدة لحسابك في مَدارِك. اضغط الزر واختر كلمة جديدة."
                : "Someone asked to set a new password for your Madarik account. Press the button and choose a new one.",
            ctaLabel: isArabic ? "تعيين كلمة مرور جديدة" : "Set a new password",
            ctaUrl: safeUrl,
            securityNote: isArabic
                ? "الرابط يعمل مرة واحدة خلال ساعتين. إن لم تطلبه فتجاهل الرسالة. كلمة مرورك الحالية باقية كما هي."
                : "The link works once, within 2 hours. If you did not ask for it, ignore this email. Your current password stays as it is.");

        var evt = new EmailRequestedDomainEvent(toEmail, subject, htmlBody);
        return new OutboxMessage(nameof(EmailRequestedDomainEvent), JsonSerializer.Serialize(evt), OutboxPriority.High, toEmail);
    }

    // The light "notebook" colours: paper, surface, ink, secondary text, margin line. Email does not read CSS variables.
    private const string Paper = "#F4EFE6";
    private const string Surface = "#FBF8F3";
    private const string Ink = "#222831";
    private const string Slate = "#393E46";
    private const string Muted = "#675E50";
    private const string Rule = "#E2D9CA";   // --line (light)
    private const string Accent = "#948979"; // decorative only (the margin line), not text

    private static string RenderEditorialEmailLayout(
        bool isArabic,
        string eyebrow,
        string heading,
        string leadParagraph,
        string ctaLabel,
        string ctaUrl,
        string securityNote)
    {
        var dir = isArabic ? "rtl" : "ltr";
        var align = isArabic ? "right" : "left";
        // The Latin name sits next to the logo only in English; an Arabic email shows just «مدارك».
        var latinName = isArabic ? string.Empty : $"""<span dir="ltr" style="font-size:14px;color:{Muted};vertical-align:middle;">&nbsp;Madarik</span>""";
        // Arabic: no letter spacing and no uppercase. Only English gets a light tracking on the small heading.
        var eyebrowStyle = isArabic ? "" : "letter-spacing:0.04em;text-transform:uppercase;";
        var fallbackLabel = isArabic
            ? "إذا لم يعمل الزر، انسخ هذا الرابط والصقه في المتصفح:"
            : "If the button does not work, copy this link into your browser:";
        // A note under the link only when there is something to say (the footer already says the mail is automatic).
        var noteBlock = string.IsNullOrEmpty(securityNote)
            ? string.Empty
            : $"""<p style="margin:0;font-size:14px;line-height:1.7;color:{Muted};">{securityNote}</p>""";
        var footerText = isArabic
            ? "مَدارِك. رسالة تلقائية، لا ترد عليها."
            : "Madarik. This is an automated message, so please do not reply.";
        // Width and height are attributes and style, so the layout keeps its place when images are blocked; the alt text then shows.
        var mark = $"""<img src="cid:{LogoContentId}" width="48" height="48" alt="مدارك" style="display:inline-block;width:48px;height:48px;border:0;border-radius:6px;vertical-align:middle;font-size:14px;color:{Ink};" />&nbsp;&nbsp;""";
        // The smallest text here is 14px, only 6px and 12px corners, and no shadow (shadows are for floating layers).
        const string fonts = "'Readex Pro','Geist',-apple-system,'Segoe UI',Tahoma,Arial,sans-serif";

        return $$"""
        <!DOCTYPE html>
        <html lang="{{(isArabic ? "ar" : "en")}}" dir="{{dir}}">
        <head>
          <meta charset="utf-8" />
          <meta name="viewport" content="width=device-width, initial-scale=1.0" />
          <meta name="color-scheme" content="light only" />
        </head>
        <body style="margin:0;padding:0;background-color:{{Paper}};font-family:{{fonts}};color:{{Ink}};direction:{{dir}};text-align:{{align}};">
          <table role="presentation" width="100%" cellspacing="0" cellpadding="0" border="0" style="background-color:{{Paper}};padding:40px 16px;">
            <tr>
              <td align="center">
                <table role="presentation" width="100%" cellspacing="0" cellpadding="0" border="0" style="max-width:560px;">
                  <tr>
                    <td dir="{{dir}}" style="padding:0 4px 20px 4px;text-align:{{align}};">
                      {{mark}}<strong style="font-size:20px;font-weight:700;color:{{Ink}};vertical-align:middle;">مدارك</strong>
                      {{latinName}}
                    </td>
                  </tr>
                  <tr>
                    <td style="background-color:{{Surface}};border:1px solid {{Rule}};border-radius:12px;padding:32px 32px 28px 32px;text-align:{{align}};">
                      <div style="width:40px;height:0;border-top:2px solid {{Accent}};font-size:0;line-height:0;margin:0 0 18px 0;">&nbsp;</div>
                      <div style="font-size:14px;font-weight:600;color:{{Muted}};margin:0 0 10px 0;{{eyebrowStyle}}">{{eyebrow}}</div>
                      <h1 style="margin:0 0 16px 0;font-size:22px;line-height:1.4;color:{{Ink}};font-weight:700;">{{heading}}</h1>
                      <p style="margin:0 0 28px 0;font-size:16px;line-height:1.8;color:{{Slate}};">{{leadParagraph}}</p>
                      <table role="presentation" cellspacing="0" cellpadding="0" border="0" style="margin:0 0 28px 0;">
                        <tr>
                          <td align="center" bgcolor="{{Ink}}" style="border-radius:6px;">
                            <a href="{{ctaUrl}}" target="_blank" style="display:inline-block;padding:13px 24px;font-size:15px;font-weight:600;color:{{Surface}};text-decoration:none;border-radius:6px;">{{ctaLabel}}</a>
                          </td>
                        </tr>
                      </table>
                      <div style="padding:14px 16px;background-color:{{Paper}};border:1px solid {{Rule}};border-radius:6px;margin:0 0 20px 0;">
                        <div style="font-size:14px;color:{{Muted}};margin:0 0 6px 0;">{{fallbackLabel}}</div>
                        <a href="{{ctaUrl}}" dir="ltr" style="font-family:'Geist Mono',Consolas,monospace;font-size:14px;color:{{Slate}};word-break:break-all;text-decoration:underline;">{{ctaUrl}}</a>
                      </div>
                      {{noteBlock}}
                    </td>
                  </tr>
                  <tr>
                    <td style="padding:18px 4px 0 4px;font-size:14px;line-height:1.6;color:{{Muted}};text-align:{{align}};">{{footerText}}</td>
                  </tr>
                </table>
              </td>
            </tr>
          </table>
        </body>
        </html>
        """;
    }

    /// <summary>
    /// An official email an admin composed: the outbox message of <see cref="RenderOfficialEmail"/>. The
    /// subject and the address are mail headers: the validator refuses control characters in them, and this refuses
    /// them again, so a line break can never add a header.
    /// </summary>
    public static OutboxMessage BuildOfficialEmail(
        string toEmail,
        string subject,
        string bodyMarkup,
        MailLanguage language,
        MailDirection direction,
        string siteUrl,
        OutboxPriority priority)
    {
        if (string.IsNullOrWhiteSpace(toEmail) || toEmail.Any(char.IsControl))
            throw new ArgumentException("The address must be one line.", nameof(toEmail));
        if (string.IsNullOrWhiteSpace(subject) || subject.Any(char.IsControl))
            throw new ArgumentException("The subject must be one line.", nameof(subject));

        var htmlBody = RenderOfficialEmail(subject, bodyMarkup, language, direction, siteUrl);
        var evt = new EmailRequestedDomainEvent(toEmail, subject, htmlBody);
        return new OutboxMessage(nameof(EmailRequestedDomainEvent), JsonSerializer.Serialize(evt), priority, toEmail);
    }

    /// <summary>
    /// The layout of a composed email: the same colours and «مدارك» header as the automatic emails, the subject as its
    /// title, the body rendered by <see cref="OfficialMailMarkup"/> in the chosen direction, and a fixed signature (team
    /// name and site address) the admin cannot edit. Unlike the automatic emails it has no button and no "do not reply"
    /// line: replies go to the From address. Every value placed in it is HTML-encoded.
    /// </summary>
    public static string RenderOfficialEmail(string subject, string bodyMarkup, MailLanguage language, MailDirection direction, string siteUrl)
    {
        var isArabic = language == MailLanguage.Arabic;
        var dir = direction == MailDirection.RightToLeft ? "rtl" : "ltr";
        var align = direction == MailDirection.RightToLeft ? "right" : "left";
        var listPadding = direction == MailDirection.RightToLeft ? "padding:0 24px 0 0;" : "padding:0 0 0 24px;";
        var styles = new OfficialMailStyles(
            Paragraph: $"margin:0 0 16px 0;font-size:16px;line-height:1.8;color:{Slate};",
            Heading: $"margin:0 0 12px 0;font-size:18px;line-height:1.5;color:{Ink};font-weight:700;",
            List: $"margin:0 0 16px 0;{listPadding}font-size:16px;line-height:1.8;color:{Slate};",
            ListItem: "margin:0 0 6px 0;",
            Link: $"color:{Ink};text-decoration:underline;");
        var body = OfficialMailMarkup.ToHtml(bodyMarkup, styles);
        var safeSubject = WebUtility.HtmlEncode(subject ?? string.Empty);
        var safeSite = WebUtility.HtmlEncode(siteUrl ?? string.Empty);
        var latinName = isArabic ? string.Empty : $"""<span dir="ltr" style="font-size:14px;color:{Muted};vertical-align:middle;">&nbsp;Madarik</span>""";
        var closing = isArabic ? "مع التحية،" : "Kind regards,";
        var team = isArabic ? "فريق مَدارِك" : "The Madarik team";
        var mark = $"""<img src="cid:{LogoContentId}" width="48" height="48" alt="مدارك" style="display:inline-block;width:48px;height:48px;border:0;border-radius:6px;vertical-align:middle;font-size:14px;color:{Ink};" />&nbsp;&nbsp;""";
        const string fonts = "'Readex Pro','Geist',-apple-system,'Segoe UI',Tahoma,Arial,sans-serif";

        return $$"""
        <!DOCTYPE html>
        <html lang="{{(isArabic ? "ar" : "en")}}" dir="{{dir}}">
        <head>
          <meta charset="utf-8" />
          <meta name="viewport" content="width=device-width, initial-scale=1.0" />
          <meta name="color-scheme" content="light only" />
          <title>{{safeSubject}}</title>
        </head>
        <body style="margin:0;padding:0;background-color:{{Paper}};font-family:{{fonts}};color:{{Ink}};direction:{{dir}};text-align:{{align}};">
          <table role="presentation" width="100%" cellspacing="0" cellpadding="0" border="0" style="background-color:{{Paper}};padding:40px 16px;">
            <tr>
              <td align="center">
                <table role="presentation" width="100%" cellspacing="0" cellpadding="0" border="0" style="max-width:560px;">
                  <tr>
                    <td dir="{{dir}}" style="padding:0 4px 20px 4px;text-align:{{align}};">
                      {{mark}}<strong style="font-size:20px;font-weight:700;color:{{Ink}};vertical-align:middle;">مدارك</strong>
                      {{latinName}}
                    </td>
                  </tr>
                  <tr>
                    <td dir="{{dir}}" style="background-color:{{Surface}};border:1px solid {{Rule}};border-radius:12px;padding:32px 32px 28px 32px;text-align:{{align}};word-break:break-word;overflow-wrap:anywhere;">
                      <div style="width:40px;height:0;border-top:2px solid {{Accent}};font-size:0;line-height:0;margin:0 0 18px 0;">&nbsp;</div>
                      <h1 style="margin:0 0 20px 0;font-size:22px;line-height:1.4;color:{{Ink}};font-weight:700;">{{safeSubject}}</h1>
                      {{body}}
                      <div style="border-top:1px solid {{Rule}};margin:24px 0 0 0;padding:16px 0 0 0;font-size:15px;line-height:1.7;color:{{Muted}};">
                        {{closing}}<br><strong style="color:{{Ink}};">{{team}}</strong><br>
                        <a href="{{safeSite}}" dir="ltr" style="color:{{Slate}};text-decoration:underline;">{{safeSite}}</a>
                      </div>
                    </td>
                  </tr>
                </table>
              </td>
            </tr>
          </table>
        </body>
        </html>
        """;
    }

    public static OutboxMessage BuildCourseCompletedCertificateEmail(
        string toEmail,
        string studentName,
        string courseTitle,
        string verifyUrl,
        bool isArabic)
    {
        // The subject is plain text (an email header), so it is built from the raw title; HTML encoding only, otherwise "&amp;" would show and Arabic would show as "&#x...;".
        var subject = isArabic
            ? $"شهادتك في «{courseTitle}» جاهزة"
            : $"Your certificate for {courseTitle} is ready";

        studentName = HtmlEncoder.Default.Encode(studentName ?? string.Empty);
        courseTitle = HtmlEncoder.Default.Encode(courseTitle ?? string.Empty);
        verifyUrl = HtmlEncoder.Default.Encode(verifyUrl ?? string.Empty);

        var htmlBody = RenderEditorialEmailLayout(
            isArabic: isArabic,
            eyebrow: isArabic ? "الشهادة" : "Certificate",
            heading: isArabic ? $"أتممت «{courseTitle}»، {studentName}" : $"You completed {courseTitle}, {studentName}",
            leadParagraph: isArabic
                ? "أنهيت كل الدروس واجتزت كل الاختبارات، فصدرت شهادتك. يمكنك تنزيلها بصيغة PDF أو مشاركة رابطها، وفيها رمز QR يفتح صفحة التحقق."
                : "You finished every lesson and passed every quiz, so your certificate is ready. Download it as a PDF or share its link. Its QR code opens the verification page.",
            ctaLabel: isArabic ? "عرض الشهادة" : "View certificate",
            ctaUrl: verifyUrl,
            securityNote: isArabic
                ? "يمكن لأي شخص معه الرابط أو رمز التحقق أن يتأكد من أن الشهادة صادرة من مَدارِك."
                : "Anyone with the link or the verification code can check that the certificate was issued by Madarik.");

        var evt = new EmailRequestedDomainEvent(toEmail, subject, htmlBody);
        return new OutboxMessage(nameof(EmailRequestedDomainEvent), System.Text.Json.JsonSerializer.Serialize(evt), recipient: toEmail);
    }

    /// <summary>
    /// A generic template for any email notification (project review, refund...). All text is HTML-encoded automatically.
    /// Always Normal priority: account-security mail goes through <see cref="BuildAccountSecurityEmail"/>.
    /// </summary>
    public static OutboxMessage BuildGenericNotificationEmail(
        string toEmail,
        string subject,
        string eyebrow,
        string heading,
        string bodyText,
        string ctaLabel,
        string ctaUrl,
        bool isArabic)
        => BuildNotification(toEmail, subject, eyebrow, heading, bodyText, ctaLabel, ctaUrl, isArabic, OutboxPriority.Normal);

    /// <summary>
    /// A notice about the account itself (email change, password changed, sign-up with an existing email): the
    /// "account security" heading and High priority, so it is never queued behind course mail.
    /// </summary>
    public static OutboxMessage BuildAccountSecurityEmail(
        string toEmail,
        string subject,
        string heading,
        string bodyText,
        string ctaLabel,
        string ctaUrl,
        bool isArabic)
        => BuildNotification(toEmail, subject, isArabic ? "أمان الحساب" : "Account security", heading, bodyText, ctaLabel, ctaUrl,
            isArabic, OutboxPriority.High);

    private static OutboxMessage BuildNotification(
        string toEmail,
        string subject,
        string eyebrow,
        string heading,
        string bodyText,
        string ctaLabel,
        string ctaUrl,
        bool isArabic,
        OutboxPriority priority)
    {
        var htmlBody = RenderEditorialEmailLayout(
            isArabic: isArabic,
            eyebrow: HtmlEncoder.Default.Encode(eyebrow ?? string.Empty),
            heading: HtmlEncoder.Default.Encode(heading ?? string.Empty),
            leadParagraph: HtmlEncoder.Default.Encode(bodyText ?? string.Empty),
            ctaLabel: HtmlEncoder.Default.Encode(ctaLabel ?? string.Empty),
            ctaUrl: HtmlEncoder.Default.Encode(ctaUrl ?? string.Empty),
            securityNote: string.Empty);

        var evt = new EmailRequestedDomainEvent(toEmail, subject, htmlBody);
        return new OutboxMessage(nameof(EmailRequestedDomainEvent), JsonSerializer.Serialize(evt), priority, toEmail);
    }
}
