using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FluentValidation;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Common;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Madarik.Application.Features.Mail;

/// <summary>
/// The fields of a composed email, shared by the preview and the send. With a <see cref="ContactMessageId"/> the
/// email is a reply: To, the subject and the language are resolved on the server from the message and the posted ones are ignored.
/// </summary>
public interface IOfficialEmailDraft
{
    string? To { get; }
    string? Subject { get; }
    string Body { get; }
    MailLanguage Language { get; }
    MailDirection Direction { get; }
    OutboxPriority Priority { get; }
    Guid? ContactMessageId { get; }
}

/// <summary>A draft with every value the server will send, after input sanitization and after the reply fields were resolved.</summary>
public sealed record ResolvedOfficialEmail(
    string To,
    string Subject,
    string Body,
    MailLanguage Language,
    MailDirection Direction,
    OutboxPriority Priority,
    Guid? ContactMessageId,
    bool RecipientIsAccount)
{
    /// <summary>
    /// SHA-256 over exactly the fields the preview rendered (and the test flag), as lower-case hex. A JSON array keeps the
    /// field boundaries unambiguous, so no two different drafts can produce the same input.
    /// </summary>
    public string Hash(bool isTest)
    {
        var canonical = JsonSerializer.Serialize(new object?[]
        {
            To, Subject, Body, (int)Language, (int)Direction, (int)Priority, ContactMessageId?.ToString("N"), isTest
        });
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }
}

/// <summary>The rules of a recipient address and a header line, shared by the validators and the reply resolution.</summary>
public static class OfficialMailRules
{
    public const int MinReplyBodyLength = 2;
    public const int MaxReplyBodyLength = 2000;

    /// <summary>No control character (CR, LF, tab and the rest) and no Unicode line or paragraph separator: a header stays one line.</summary>
    public static bool IsOneLine(string? value) => value is not null && !value.Any(BreaksTheLine);

    public static bool BreaksTheLine(char c)
        => char.IsControl(c) || CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;

    /// <summary>One bare address: the site's strict address rule and the mail library's parser agree, with no display name.</summary>
    public static bool IsBareAddress(string? value, IMailboxAddressCheck mailbox)
        => !string.IsNullOrWhiteSpace(value)
           && string.Equals(value, value.Trim(), StringComparison.Ordinal)
           && IsOneLine(value)
           && ContentRules.IsStrictEmail(value)
           && mailbox.IsOneBareAddress(value);

    /// <summary>
    /// Reserved names that receive no mail (RFC 2606, 6761): the top-level domains test, invalid, example, localhost and
    /// local, and any domain with an "example" label (example.com, mail.example.org). The seeded learners live on madarik.test.
    /// </summary>
    public static bool IsReservedDomain(string? address)
    {
        var at = address?.LastIndexOf('@') ?? -1;
        if (at < 0)
            return true;

        var labels = address![(at + 1)..].Trim().TrimEnd('.').ToLowerInvariant().Split('.');
        return labels[^1] is "test" or "invalid" or "example" or "localhost" or "local"
               || labels.Contains("example", StringComparer.Ordinal);
    }

    /// <summary>Whether the composer may mail this address here.</summary>
    public static bool IsAllowedRecipient(string? address, OfficialMailOptions options)
        => options.AllowReservedRecipientDomains || !IsReservedDomain(address);
}

/// <summary>The field rules of a draft; the preview's and the send's validators both include them.</summary>
public sealed class OfficialEmailDraftRules<T> : AbstractValidator<T> where T : IOfficialEmailDraft
{
    public OfficialEmailDraftRules(IMailboxAddressCheck mailbox, IOptions<OfficialMailOptions> options)
    {
        // A reply's To and subject come from the message on the server, so only a standalone email checks the posted ones.
        When(x => x.ContactMessageId is null, () =>
        {
            RuleFor(x => x.To!)
                .Cascade(CascadeMode.Stop)
                .NotEmpty()
                .MaximumLength(OfficialEmail.MaxToEmailLength)
                .Must(OfficialMailRules.IsOneLine)
                .WithText("Val_MailHeaderLine", "Use one line, without line breaks, tabs or other control characters.")
                .Must(to => OfficialMailRules.IsBareAddress(to, mailbox))
                .WithText("Val_MailOneAddress", "Enter one email address only, without a name, angle brackets, commas or spaces.")
                .Must(to => OfficialMailRules.IsAllowedRecipient(to, options.Value))
                .WithText("Val_MailReservedAddress", "This is a reserved test address that receives no mail. Enter a real address.");

            RuleFor(x => x.Subject!)
                .Cascade(CascadeMode.Stop)
                .NotEmpty()
                .Length(OfficialEmail.MinSubjectLength, OfficialEmail.MaxSubjectLength)
                .Must(OfficialMailRules.IsOneLine)
                .WithText("Val_MailHeaderLine", "Use one line, without line breaks, tabs or other control characters.")
                .NoBidiControls();
        });

        RuleFor(x => x.ContactMessageId!.Value).Id().When(x => x.ContactMessageId is not null);

        RuleFor(x => x.Body)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .NoBidiControls()
            .Must(body => OfficialMailMarkup.Check(body) != OfficialMailMarkupProblem.UnsafeLink)
            .WithText("Val_MailLink", "A link must start with https:// or be a mailto: link to one address.");
        RuleFor(x => x.Body)
            .MaximumLength(OfficialMailMarkup.MaxLength)
            .When(x => x.ContactMessageId is null);
        // A reply to a message has its own limits.
        RuleFor(x => x.Body)
            .Length(OfficialMailRules.MinReplyBodyLength, OfficialMailRules.MaxReplyBodyLength)
            .When(x => x.ContactMessageId is not null && !string.IsNullOrEmpty(x.Body));

        RuleFor(x => x.Language).IsInEnum();
        RuleFor(x => x.Direction).IsInEnum();
        // The High lane is kept for account security mail (5 of every 20 batch seats are Normal's); a composed email never takes it.
        RuleFor(x => x.Priority)
            .Equal(OutboxPriority.Normal)
            .WithText("Val_MailPriority", "A composed email is always sent with normal priority.");
    }
}

/// <summary>Turns posted fields into the email the server will send; a reply's To, subject and language come from the message.</summary>
public static class OfficialEmailDrafts
{
    private const string ReplyPrefixEn = "Re: ";
    private const string ReplyPrefixAr = "ردّ: ";

    /// <summary>The caller must be an admin; anyone else is told the item does not exist.</summary>
    public static string RequireAdmin(ICurrentUser currentUser)
    {
        if (!currentUser.IsAdmin || string.IsNullOrWhiteSpace(currentUser.UserId))
            throw new NotFoundException("OfficialEmail", "composer");
        return currentUser.UserId;
    }

    public static async Task<ResolvedOfficialEmail> ResolveAsync(
        IOfficialEmailDraft draft,
        IAppDbContext dbContext,
        IUserDirectory directory,
        IMailboxAddressCheck mailbox,
        OfficialMailOptions options,
        CancellationToken ct)
    {
        if (draft.ContactMessageId is not { } messageId)
        {
            var to = draft.To!.Trim().ToLowerInvariant();
            return new ResolvedOfficialEmail(to, draft.Subject!.Trim(), draft.Body, draft.Language, draft.Direction, draft.Priority,
                null, await directory.IsAccountEmailAsync(to, ct));
        }

        var message = await dbContext.ContactMessages.AsNoTracking()
            .Where(m => m.Id == messageId)
            .Select(m => new { m.Email, m.Subject, m.Message, m.SenderUserId, m.Status })
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException(nameof(ContactMessage), messageId);

        if (message.Status == ContactMessageStatus.Closed)
            throw new BusinessRuleException(
                "This message is closed, so it takes no reply. The sender can write a new message.",
                "هذه الرسالة مغلقة، فلا يُرد عليها. يمكن للمرسل أن يكتب رسالة جديدة.");

        string recipient;
        MailLanguage language;
        if (message.SenderUserId is { } senderId)
        {
            // A student: the account's current address, never the one stored on the message.
            recipient = await directory.GetEmailAsync(senderId, ct)
                ?? throw new BusinessRuleException(
                    "The account that sent this message was deleted, so it cannot be replied to.",
                    "حُذف الحساب الذي أرسل هذه الرسالة، فلا يمكن الرد عليها.");
            language = await directory.PrefersArabicAsync(recipient, ct) == false ? MailLanguage.English : MailLanguage.Arabic;
        }
        else
        {
            // A visitor: the address on the message, and the language the visitor wrote in.
            recipient = message.Email;
            language = HasArabicLetter(message.Subject) || HasArabicLetter(message.Message) ? MailLanguage.Arabic : MailLanguage.English;
        }

        recipient = recipient.Trim().ToLowerInvariant();
        if (!OfficialMailRules.IsBareAddress(recipient, mailbox) || !OfficialMailRules.IsAllowedRecipient(recipient, options))
            throw new BusinessRuleException(
                "The address of this message cannot receive mail.",
                "عنوان هذه الرسالة لا يستقبل البريد.");

        // A visitor's subject is never echoed into the mail header: anyone can type one, so the reply would carry their
        // text from the site's address. A student keeps "Re: <their subject>".
        var subject = message.SenderUserId is null ? VisitorReplySubject(language) : ReplySubject(message.Subject, language);
        return new ResolvedOfficialEmail(recipient, subject, draft.Body, language, draft.Direction,
            draft.Priority, messageId, RecipientIsAccount: message.SenderUserId is not null);
    }

    public const string VisitorReplySubjectEn = "Re: your message to Madarik";
    public const string VisitorReplySubjectAr = "ردّ على رسالتك إلى مَدارِك";

    /// <summary>The fixed subject of a reply to a visitor's message, in the reply's language.</summary>
    public static string VisitorReplySubject(MailLanguage language)
        => language == MailLanguage.Arabic ? VisitorReplySubjectAr : VisitorReplySubjectEn;

    /// <summary>"Re: " plus the message's subject, made one line without direction controls and cut to the subject limit.</summary>
    public static string ReplySubject(string? original, MailLanguage language)
    {
        var cleaned = string.Join(' ', string.Concat((original ?? string.Empty)
                .Select(c => OfficialMailRules.BreaksTheLine(c) || DirectionControls.IsRefused(c) ? ' ' : c))
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (cleaned.Length == 0)
            cleaned = language == MailLanguage.Arabic ? "رسالتك" : "Your message";

        var subject = (language == MailLanguage.Arabic ? ReplyPrefixAr : ReplyPrefixEn) + cleaned;
        return subject.Length <= OfficialEmail.MaxSubjectLength ? subject : subject[..OfficialEmail.MaxSubjectLength].TrimEnd();
    }

    // The Arabic block, U+0600 to U+06FF.
    private static bool HasArabicLetter(string? text) => text is not null && text.Any(c => c >= 0x0600 && c <= 0x06FF);
}
