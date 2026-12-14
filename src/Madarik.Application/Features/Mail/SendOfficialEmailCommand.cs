using FluentValidation;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Application.Features.Admin;
using Madarik.Application.Features.Notices;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Domain.Events;
using Madarik.Domain.Exceptions;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Madarik.Application.Features.Mail;

/// <summary>
/// Queues one official email that was previewed, the standalone send and the reply to a contact message
/// alike. <see cref="IsTest"/> sends the same email to the admin's own address only. <see cref="RowVersion"/> is the
/// message's version for a reply (null for a standalone email). <see cref="ConfirmedUnknownRecipient"/> is the admin's
/// confirmation that a standalone address no account uses is meant.
/// </summary>
public sealed record SendOfficialEmailCommand(
    string? To,
    string? Subject,
    string Body,
    MailLanguage Language,
    MailDirection Direction,
    OutboxPriority Priority,
    Guid? ContactMessageId,
    bool IsTest,
    string? SendToken,
    byte[]? RowVersion,
    bool ConfirmedUnknownRecipient) : ICommand<SendOfficialEmailResult>, IOfficialEmailDraft;

public enum SendOfficialEmailOutcome
{
    Queued = 0,
    /// <summary>The token was used already: the email it previewed is queued once, and this post queued nothing.</summary>
    AlreadyQueued,
    /// <summary>A standalone address no account uses; send again with the confirmation.</summary>
    ConfirmationRequired,
    /// <summary>Missing, tampered, expired, another admin's or a changed draft: preview again.</summary>
    PreviewInvalid,
    HourlyLimitReached,
    DailyLimitReached,
    /// <summary>The address has too many failed deliveries in the last 30 days.</summary>
    RecipientBlocked,
    /// <summary>A reply from a stale page: another admin answered or closed the message after it was opened. Nothing was saved.</summary>
    MessageChanged
}

/// <summary>The outcome of sending an official email.</summary>
/// <param name="RetryAfter">For a limit: when the oldest send in the window leaves it.</param>
public sealed record SendOfficialEmailResult(SendOfficialEmailOutcome Outcome, Guid? OfficialEmailId = null, TimeSpan? RetryAfter = null)
{
    public bool IsQueued => Outcome == SendOfficialEmailOutcome.Queued;
}

public sealed class SendOfficialEmailCommandValidator : AbstractValidator<SendOfficialEmailCommand>
{
    public SendOfficialEmailCommandValidator(IMailboxAddressCheck mailbox, IOptions<OfficialMailOptions> options)
        => Include(new OfficialEmailDraftRules<SendOfficialEmailCommand>(mailbox, options));
}

public sealed class SendOfficialEmailCommandHandler(
    IAppDbContext dbContext,
    ICurrentUser currentUser,
    IUserDirectory directory,
    IMailboxAddressCheck mailbox,
    IMailSendTokenSigner signer,
    IRequestThrottle throttle,
    IActivityLogger activityLogger,
    IRealtimeNotificationService notifications,
    IOptions<AppOptions> appOptions,
    IOptions<OfficialMailOptions> mailOptions,
    TimeProvider clock,
    ILogger<SendOfficialEmailCommandHandler> logger)
    : ICommandHandler<SendOfficialEmailCommand, SendOfficialEmailResult>
{
    /// <summary>Sends per admin in any hour, test sends included.</summary>
    public const int PerAdminPerHour = 30;
    /// <summary>Sends for the whole site in any 24 hours, test sends included.</summary>
    public const int SitePerDay = 150;
    /// <summary>Dead letters to one address within <see cref="DeadLetterWindow"/> that block it.</summary>
    public const int DeadLettersThatBlock = 3;
    public static readonly TimeSpan DeadLetterWindow = TimeSpan.FromDays(30);

    /// <summary>One lock for every send: the daily limit is the site's, so two sends by any admins must not both count the last place.</summary>
    public const string LockKey = "official-mail:send";
    private static readonly TimeSpan LockWindow = TimeSpan.FromSeconds(30);

    public const string NoticeKind = "MessageReplied";
    public const string NoticeEn = "The team replied to your message.";
    public const string NoticeAr = "ردّ الفريق على رسالتك.";

    /// <summary>The student's own thread page, where the reply text is shown (the notice never carries it).</summary>
    public static string ThreadPath(Guid messageId) => $"/student/messages/{messageId}";

    public async ValueTask<SendOfficialEmailResult> Handle(SendOfficialEmailCommand request, CancellationToken ct)
    {
        var adminId = OfficialEmailDrafts.RequireAdmin(currentUser);
        var options = mailOptions.Value;
        var email = await OfficialEmailDrafts.ResolveAsync(request, dbContext, directory, mailbox, options, ct);

        // A test goes to the admin's own address; the token still covers the draft that was previewed.
        var recipient = request.IsTest
            ? await PreviewOfficialEmailQueryHandler.TestRecipientAsync(adminId, currentUser, directory, mailbox, options, ct)
              ?? throw PreviewOfficialEmailQueryHandler.NoTestRecipient()
            : email.To;

        var token = signer.Check(request.SendToken, adminId, email.Hash(request.IsTest));
        if (!token.IsValid)
            return await RefuseAsync(SendOfficialEmailOutcome.PreviewInvalid, $"token {token.Verdict}", recipient, email, null, ct);

        if (!request.IsTest && email.ContactMessageId is null && !email.RecipientIsAccount && !request.ConfirmedUnknownRecipient)
            return new SendOfficialEmailResult(SendOfficialEmailOutcome.ConfirmationRequired);

        // Fail closed: without the lock (another send holds it, or the throttle store is down) the limits cannot be
        // counted safely, so nothing is sent.
        var held = await throttle.TryLockAsync(LockKey, LockWindow, ct);
        if (!held.Acquired)
            throw new BusinessRuleException(
                "Another email is being sent right now. Open the sent list in a moment, then try again if yours is not there.",
                "يجري إرسال رسالة أخرى الآن. افتح قائمة المرسَل بعد لحظة، ثم أعد المحاولة إن لم تجد رسالتك.");
        try
        {
            return await SendAsync(request, adminId, email, recipient, token.Nonce, ct);
        }
        finally
        {
            await throttle.ReleaseAsync(LockKey, held.Holder, CancellationToken.None);
        }
    }

    private async Task<SendOfficialEmailResult> SendAsync(
        SendOfficialEmailCommand request, string adminId, ResolvedOfficialEmail email, string recipient, Guid nonce, CancellationToken ct)
    {
        // A replay of a used token (reload, second tab): nothing new, and not counted as a limit refusal.
        if (await NonceUsedAsync(nonce, ct))
            return new SendOfficialEmailResult(SendOfficialEmailOutcome.AlreadyQueued);

        var now = clock.GetUtcNow().UtcDateTime;
        // Every record counts, erased and test rows too (IgnoreQueryFilters: a record is a send that happened).
        var sends = dbContext.OfficialEmails.IgnoreQueryFilters().AsNoTracking();

        var hourStart = now.AddHours(-1);
        var mine = sends.Where(e => e.SentByUserId == adminId && e.CreatedAtUtc > hourStart);
        if (await mine.CountAsync(ct) >= PerAdminPerHour)
        {
            var oldest = await mine.MinAsync(e => e.CreatedAtUtc, ct);
            return await RefuseAsync(SendOfficialEmailOutcome.HourlyLimitReached, "hourly limit", recipient, email, oldest.AddHours(1) - now, ct);
        }

        var dayStart = now.AddDays(-1);
        var site = sends.Where(e => e.CreatedAtUtc > dayStart);
        if (await site.CountAsync(ct) >= SitePerDay)
        {
            var oldest = await site.MinAsync(e => e.CreatedAtUtc, ct);
            return await RefuseAsync(SendOfficialEmailOutcome.DailyLimitReached, "daily limit", recipient, email, oldest.AddDays(1) - now, ct);
        }

        var deadSince = now - DeadLetterWindow;
        var deadLetters = await dbContext.OutboxMessages.AsNoTracking()
            .CountAsync(o => o.Recipient == recipient && o.IsDeadLetter && o.OccurredOnUtc > deadSince, ct);
        if (deadLetters >= DeadLettersThatBlock)
            return await RefuseAsync(SendOfficialEmailOutcome.RecipientBlocked, "blocked recipient", recipient, email, null, ct);

        // A reply moves the message to Replied in the same save; a stale form is refused before anything is written.
        ContactMessage? message = null;
        if (email.ContactMessageId is { } messageId && !request.IsTest)
        {
            message = await dbContext.ContactMessages.FirstOrDefaultAsync(m => m.Id == messageId, ct)
                ?? throw new NotFoundException(nameof(ContactMessage), messageId);
            try
            {
                dbContext.ExpectRowVersion(message, request.RowVersion);
            }
            catch (DbUpdateConcurrencyException)
            {
                return MessageChanged();
            }
            message.MarkReplied();   // a message closed since the checks above is refused
            // The row is written even when it was Replied already, so a second admin's reply from a stale page is refused.
            AdminInbox.RecordStaffAnswer(dbContext, message);
        }

        var outbox = EmailTemplates.BuildOfficialEmail(
            recipient, email.Subject, email.Body, email.Language, email.Direction, appOptions.Value.PublicBaseUrl, email.Priority);
        var record = new OfficialEmail(adminId, recipient, email.Subject, email.Body, email.Language, email.Direction, email.Priority,
            request.IsTest, nonce, email.ContactMessageId, outbox.Id);
        await dbContext.OutboxMessages.AddAsync(outbox, ct);
        await dbContext.OfficialEmails.AddAsync(record, ct);

        // A student's inbox gets a fixed sentence and a link to their own thread, never the reply text.
        var student = message?.SenderUserId;
        if (message is not null && student is not null)
            NoticeInbox.Add(dbContext, student, NoticeKind, NoticeEn, NoticeAr, ThreadPath(message.Id));

        await activityLogger.StageAsync(
            request.IsTest ? "Mail.TestSent" : "Mail.Sent", nameof(OfficialEmail), record.Id.ToString(),
            AuditDetails(recipient, email.Subject, email.Priority, email.ContactMessageId), ct);

        try
        {
            await dbContext.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // The message row changed between the read and this save (its UPDATE carried the page's version).
            return MessageChanged();
        }
        catch (DbUpdateException)
        {
            // Two posts of one token at once both passed the check above; the unique index on SendNonce keeps one, and this
            // save, with the message status, the notice and the audit row in it, is rolled back as a whole.
            dbContext.ResetTracking();
            if (await NonceUsedAsync(nonce, ct))
                return new SendOfficialEmailResult(SendOfficialEmailOutcome.AlreadyQueued);
            throw;
        }

        if (student is not null)
        {
            try
            {
                await notifications.NotifyUserAsync(student, NoticeKind, NoticeEn, NoticeAr, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The stored notice is in the inbox already; a live push that fails is not a failed send.
                logger.LogWarning(ex, "The live notice of a staff reply could not be pushed.");
            }
        }

        return new SendOfficialEmailResult(SendOfficialEmailOutcome.Queued, record.Id);
    }

    /// <summary>A stale reply page: nothing of this send is kept, and the admin is sent to the message's current state.</summary>
    private SendOfficialEmailResult MessageChanged()
    {
        dbContext.ResetTracking();
        logger.LogInformation("A reply was refused: the message changed after the page was opened.");
        return new SendOfficialEmailResult(SendOfficialEmailOutcome.MessageChanged);
    }

    private Task<bool> NonceUsedAsync(Guid nonce, CancellationToken ct)
        => dbContext.OfficialEmails.IgnoreQueryFilters().AsNoTracking().AnyAsync(e => e.SendNonce == nonce, ct);

    /// <summary>A limit, a blocked recipient or a token refusal: one audit row with To and subject (never the body), nothing else saved.</summary>
    private async Task<SendOfficialEmailResult> RefuseAsync(
        SendOfficialEmailOutcome outcome, string reason, string recipient, ResolvedOfficialEmail email, TimeSpan? retryAfter, CancellationToken ct)
    {
        dbContext.ResetTracking();
        await activityLogger.LogAsync("Mail.Refused", nameof(OfficialEmail), email.ContactMessageId?.ToString() ?? "-",
            $"Refused ({reason}). " + AuditDetails(recipient, email.Subject, email.Priority, email.ContactMessageId), ct);
        return new SendOfficialEmailResult(outcome, RetryAfter: retryAfter is { } wait ? TimeSpan.FromTicks(Math.Max(0, wait.Ticks)) : null);
    }

    private static string AuditDetails(string recipient, string subject, OutboxPriority priority, Guid? messageId)
        => $"To: {recipient}; Subject: {subject}; Priority: {priority}" + (messageId is { } id ? $"; Message: {id}" : string.Empty);
}
