using Madarik.Domain.Common;
using Madarik.Domain.Enums;

namespace Madarik.Domain.Entities;

/// <summary>
/// The record of one email an admin sent from the composer, or one test send. The body is the
/// small official-mail markup text (never HTML) and is stored encrypted. Not in the interceptor's tracked types:
/// its audit rows are written explicitly and never carry the body. Hard-deleted <see cref="RetentionDays"/> days after sending.
/// </summary>
public sealed class OfficialEmail : AuditableEntity, IErasablePersonalData
{
    public const int RetentionDays = 365;
    public const int MaxToEmailLength = 256;
    public const int MinSubjectLength = 3;
    public const int MaxSubjectLength = 150;

    public string SentByUserId { get; private set; } = string.Empty;
    /// <summary>One bare address, trimmed and in lower case, so erasure and export match it exactly.</summary>
    public string ToEmail { get; private set; } = string.Empty;
    public string Subject { get; private set; } = string.Empty;
    /// <summary>The markup text; empty for a test send, which keeps no body.</summary>
    public string Body { get; private set; } = string.Empty;
    public MailLanguage Language { get; private set; }
    public MailDirection Direction { get; private set; }
    public OutboxPriority Priority { get; private set; }
    /// <summary>A test send: hidden from the sent list, no body kept, counted toward the limits.</summary>
    public bool IsTest { get; private set; }
    /// <summary>Set when the email is a reply to a contact message.</summary>
    public Guid? ContactMessageId { get; private set; }
    /// <summary>A plain column, not a foreign key: outbox rows are purged after 30 days.</summary>
    public Guid? OutboxMessageId { get; private set; }
    public OfficialEmailStatus Status { get; private set; } = OfficialEmailStatus.Queued;
    /// <summary>The single-use send token's nonce; unique, so a replayed token loses on the index.</summary>
    public Guid SendNonce { get; private set; }

    private OfficialEmail() { }

    public OfficialEmail(
        string sentByUserId,
        string toEmail,
        string subject,
        string body,
        MailLanguage language,
        MailDirection direction,
        OutboxPriority priority,
        bool isTest,
        Guid sendNonce,
        Guid? contactMessageId,
        Guid? outboxMessageId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sentByUserId);
        ArgumentException.ThrowIfNullOrWhiteSpace(toEmail);
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        if (sendNonce == Guid.Empty)
            throw new ArgumentException("A send needs the nonce of its token.", nameof(sendNonce));

        SentByUserId = sentByUserId;
        ToEmail = toEmail.Trim().ToLowerInvariant();
        Subject = subject.Trim();
        Language = language;
        Direction = direction;
        Priority = priority;
        IsTest = isTest;
        SendNonce = sendNonce;
        OutboxMessageId = outboxMessageId;
        // A test send goes to the admin's own address: it keeps no body and is never a reply to a message.
        Body = isTest ? string.Empty : body;
        ContactMessageId = isTest ? null : contactMessageId;
    }

    /// <summary>Account deletion: the rows sent to the account's address lose the address, the subject and the body.</summary>
    public void ErasePersonalData(string tombstoneUserId)
    {
        ToEmail = ErasedPerson.Email;
        Subject = string.Empty;
        Body = string.Empty;
    }
}
