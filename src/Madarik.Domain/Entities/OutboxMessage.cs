using Madarik.Domain.Common;
using Madarik.Domain.Enums;

namespace Madarik.Domain.Entities;

public sealed class OutboxMessage : BaseEntity, ICreationTimed
{

    public string Type { get; private set; } = string.Empty;

    /// <summary>
    /// Stored encrypted (it holds activation and password-reset links that work until the mail is sent), so it cannot
    /// be searched; <see cref="Recipient"/> is the column to filter on.
    /// </summary>
    public string ContentJson { get; private set; } = string.Empty;

    /// <summary>
    /// The mail's address, trimmed and in lower case (null for an event that is not a mail). Account erasure deletes the
    /// account's own mail by this exact address: a substring search of the content matched every address containing it.
    /// </summary>
    public string? Recipient { get; private set; }
    public DateTime OccurredOnUtc { get; private set; }
    public DateTime? ProcessedOnUtc { get; private set; }
    /// <summary>null = due now (even before the interceptor stamps it).</summary>
    public DateTime? NextAttemptAtUtc { get; private set; }
    public string? Error { get; private set; }
    public int RetryCount { get; private set; }
    public bool IsDeadLetter { get; private set; }
    /// <summary>High is sent before Normal; within a priority, oldest first.</summary>
    public OutboxPriority Priority { get; private set; }

    private OutboxMessage() { } // EF Core

    public OutboxMessage(string type, string contentJson, OutboxPriority priority = OutboxPriority.Normal, string? recipient = null)
    {
        Type = type;
        ContentJson = contentJson;
        Priority = priority;
        Recipient = NormalizeRecipient(recipient);
    }

    /// <summary>The form <see cref="Recipient"/> is stored and compared in.</summary>
    public static string? NormalizeRecipient(string? email)
        => string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToLowerInvariant();

    /// <summary>
    /// The time comes from the same TimeProvider the outbox processor compares against: AuditAndOutboxInterceptor calls it
    /// for every new message, so the scheduling of a message does not depend on the machine clock at the moment the object is created.
    /// </summary>
    public void StampCreated(DateTime nowUtc) => StampScheduled(nowUtc);

    public void StampScheduled(DateTime nowUtc)
    {
        OccurredOnUtc = nowUtc;
        NextAttemptAtUtc = nowUtc;
    }

    /// <summary>
    /// Claims the message before sending it: no other server picks it up until leaseUntilUtc. If this server stops during sending, it returns
    /// to the queue after the lease expires (at-least-once delivery, nothing is lost).
    /// </summary>
    public void Claim(DateTime leaseUntilUtc) => NextAttemptAtUtc = leaseUntilUtc;

    public void MarkProcessed(DateTime nowUtc)
    {
        ProcessedOnUtc = nowUtc;
        Error = null;
    }

    /// <summary>
    /// After sending, the content is replaced with a summary (recipient and subject): activation and password reset messages used to stay in the database
    /// for 30 days as text with their links still valid.
    /// </summary>
    public void RedactContent(string summaryJson) => ContentJson = summaryJson;

    public void RecordFailure(string errorMessage, DateTime nowUtc, int maxRetries = 5)
    {
        RetryCount++;
        Error = errorMessage;
        if (RetryCount >= maxRetries)
        {
            IsDeadLetter = true;
        }
        else
        {
            NextAttemptAtUtc = nowUtc.AddSeconds(Math.Pow(2, RetryCount) * 5);
        }
    }
}
