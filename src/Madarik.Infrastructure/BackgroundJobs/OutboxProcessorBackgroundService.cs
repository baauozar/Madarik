using System.Text.Json;
using Madarik.Application.Common.Diagnostics;
using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Enums;
using Madarik.Domain.Events;
using Madarik.Infrastructure.Email;
using Madarik.Infrastructure.Persistence;
using Madarik.Infrastructure.Resilience;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Madarik.Infrastructure.BackgroundJobs;

/// <summary>
/// Reads outbox messages from the ContentJson column (which is where EmailTemplates and the interceptor actually write)
/// and respects NextAttemptAtUtc to apply exponential backoff.
/// Order: Priority (High first), then OccurredOnUtc. A failed High message gets a later NextAttemptAtUtc, so it never
/// blocks the queue. <see cref="NormalReserve"/> seats of every batch go to Normal mail when some is due, so a flood of
/// High mail (for example sign-up links) cannot starve course mail.
/// </summary>
public sealed class OutboxProcessorBackgroundService(
    IServiceScopeFactory scopeFactory,
    TimeProvider clock,
    ILogger<OutboxProcessorBackgroundService> logger) : BackgroundService
{
    internal static readonly TimeSpan StartDelay = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan PollingInterval = TimeSpan.FromSeconds(15);
    internal const int BatchSize = 20;

    /// <summary>Seats of each batch kept for due Normal mail; High mail fills them only when no Normal mail is due.</summary>
    internal const int NormalReserve = 5;

    /// <summary>How long a message is claimed by one server; much longer than the timeout for sending one email.</summary>
    internal static readonly TimeSpan ClaimLease = TimeSpan.FromMinutes(5);

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => RunAsync(stoppingToken);

    /// <summary>The processing loop (internal so tests can drive it with a fake clock).</summary>
    internal async Task RunAsync(CancellationToken stoppingToken)
    {
        if (!await DelayAsync(StartDelay, stoppingToken))
            return;

        while (!stoppingToken.IsCancellationRequested)
        {
            var runAgainAtOnce = false;
            try
            {
                runAgainAtOnce = (await ProcessPendingBatchAsync(stoppingToken)).RunAgainAtOnce;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unexpected error while processing Outbox message batch.");
            }

            // A full batch with progress means more is waiting (a large announcement): drain it now instead of
            // sending 20 mails every 15 s. Every claimed message leaves the due set (sent, backed off or leased),
            // so this ends when the queue is empty.
            if (!runAgainAtOnce && !await DelayAsync(PollingInterval, stoppingToken))
                return;
        }
    }

    private async Task<bool> DelayAsync(TimeSpan delay, CancellationToken ct)
    {
        try
        {
            await Task.Delay(delay, clock, ct);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>What one batch did; decides whether the loop runs again at once or waits for the next poll.</summary>
    internal readonly record struct BatchOutcome(int Taken, int Claimed, bool StoppedByCircuit)
    {
        /// <summary>Again at once only when the batch was full, at least one message was claimed and SMTP is not known to be down.</summary>
        public bool RunAgainAtOnce => Taken >= BatchSize && Claimed > 0 && !StoppedByCircuit;
    }

    internal async Task<BatchOutcome> ProcessPendingBatchAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var emailSender = scope.ServiceProvider.GetRequiredService<IEmailSenderService>();
        var now = clock.GetUtcNow().UtcDateTime;

        var pendingMessages = await TakeDueBatchAsync(dbContext, now, ct);

        if (pendingMessages.Count == 0)
            return new BatchOutcome(0, 0, false);

        var circuitBreaker = scope.ServiceProvider.GetRequiredService<ExternalServiceCircuitBreaker>();
        var claimed = 0;
        var stoppedByCircuit = false;

        foreach (var msg in pendingMessages)
        {
            // SMTP is known to be down: stop here and retry the rest later. Counting it as a failure would burn one of each
            // message's five attempts, so a short outage could dead-letter the whole queue.
            if (circuitBreaker.IsCircuitOpen)
            {
                stoppedByCircuit = true;
                break;
            }

            if (!await TryClaimAsync(dbContext, msg, ct))
                continue;
            claimed++;

            if (!await SendOneAsync(dbContext, emailSender, msg, ct))
            {
                stoppedByCircuit = true;
                break;
            }
        }

        return new BatchOutcome(pendingMessages.Count, claimed, stoppedByCircuit || circuitBreaker.IsCircuitOpen);
    }

    /// <summary>
    /// Sends (or, for a non-email event, acknowledges) one claimed message and saves what happened. False when the circuit
    /// breaker refused the send: SMTP went down during this batch, the message is left as it was and the batch stops.
    /// </summary>
    private async Task<bool> SendOneAsync(
        AppDbContext dbContext, IEmailSenderService emailSender, Domain.Entities.OutboxMessage msg, CancellationToken ct)
    {
        string? sentSummary = null;
        try
        {
            if (string.Equals(msg.Type, nameof(EmailRequestedDomainEvent), StringComparison.Ordinal))
            {
                var email = JsonSerializer.Deserialize<EmailRequestedDomainEvent>(msg.ContentJson)
                    ?? throw new InvalidOperationException("Outbox email payload is empty or malformed.");

                if (string.IsNullOrWhiteSpace(email.ToEmail))
                    throw new InvalidOperationException("Outbox email has no recipient.");

                await emailSender.SendEmailAsync(email.ToEmail, email.Subject, email.HtmlBody, ct, MessageIdFor(msg));
                MadarikDiagnostics.EmailsProcessed.Add(1, new KeyValuePair<string, object?>("outcome", "sent"));

                // We do not keep the message body (it holds activation/reset links that are still valid) after sending; the recipient and subject are enough for the admin screen.
                sentSummary = JsonSerializer.Serialize(email with { HtmlBody = "[sent - body removed]" });
            }
            else
            {
                // Other domain events (StudentEnrolled, CourseCreated...) are only logged for now.
                // Add a handler here for each event type when you need it, instead of sending them as a raw email to the admin.
                logger.LogInformation("Outbox event {EventType} ({MessageId}) acknowledged.", msg.Type, msg.Id);
            }

            if (sentSummary is null)
                msg.MarkProcessed(clock.GetUtcNow().UtcDateTime);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (CircuitOpenException)
        {
            return false; // opened by the previous message's failure: leave this one untouched
        }
        catch (PermanentDeliveryException ex)
        {
            // Retrying cannot help: a dead letter now, visible to the admin, instead of five attempts over minutes.
            logger.LogWarning(ex, "Outbox message {MessageId} cannot be delivered.", msg.Id);
            MadarikDiagnostics.EmailsProcessed.Add(1, new KeyValuePair<string, object?>("outcome", "undeliverable"));
            msg.RecordFailure(OutboxErrorText.From(ex), clock.GetUtcNow().UtcDateTime, maxRetries: 1);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Outbox message {MessageId} ({EventType}) failed attempt {Attempt}.",
                msg.Id, msg.Type, msg.RetryCount + 1);
            if (string.Equals(msg.Type, nameof(EmailRequestedDomainEvent), StringComparison.Ordinal))
                MadarikDiagnostics.EmailsProcessed.Add(1, new KeyValuePair<string, object?>("outcome", "failed"));
            msg.RecordFailure(OutboxErrorText.From(ex), clock.GetUtcNow().UtcDateTime);
        }

        if (sentSummary is not null)
        {
            // The email has really gone out: record it as sent, separately from the failure path, otherwise it would be sent again. Only the save is retried,
            // and if it fails completely the message stays claimed (ClaimLease) and keeps the same Message-ID.
            await MarkSentAsync(dbContext, msg, sentSummary, ct);
            return true;
        }

        // Save after every message: one save at the end meant a later save failure re-sent every email of the batch.
        await SaveOutcomeAsync(dbContext, msg, ct);
        return true;
    }

    /// <summary>
    /// The due messages of one batch: High first, but at least <see cref="NormalReserve"/> seats for due Normal mail, and
    /// any seat one priority leaves empty goes to the other. Each list is in OccurredOnUtc order.
    /// </summary>
    internal static async Task<List<Domain.Entities.OutboxMessage>> TakeDueBatchAsync(AppDbContext dbContext, DateTime now, CancellationToken ct)
    {
        var due = dbContext.OutboxMessages
            .Where(m => m.ProcessedOnUtc == null &&
                        !m.IsDeadLetter &&
                        (m.NextAttemptAtUtc == null || m.NextAttemptAtUtc <= now));

        var normal = await due.Where(m => m.Priority == OutboxPriority.Normal)
            .OrderBy(m => m.OccurredOnUtc)
            .Take(BatchSize)
            .ToListAsync(ct);
        var high = await due.Where(m => m.Priority != OutboxPriority.Normal)
            .OrderByDescending(m => m.Priority)
            .ThenBy(m => m.OccurredOnUtc)
            .Take(BatchSize - Math.Min(NormalReserve, normal.Count))
            .ToListAsync(ct);

        return [.. high, .. normal.Take(BatchSize - high.Count)];
    }

    /// <summary>
    /// Saves the result of a message that was not sent (failure, or an event that is only logged). An error here used to stop the whole batch and leave the entity modified in memory,
    /// so claiming the next message failed too. Now: the message is detached and stays claimed until ClaimLease ends, then it is retried, and the batch carries on.
    /// </summary>
    private async Task SaveOutcomeAsync(AppDbContext dbContext, Domain.Entities.OutboxMessage msg, CancellationToken ct)
    {
        try
        {
            await dbContext.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Saving the outcome of outbox message {MessageId} failed; it will be retried after the claim lease.", msg.Id);
            dbContext.Entry(msg).State = EntityState.Detached;
        }
    }

    /// <summary>A stable Message-ID for each outbox row: a rare resend carries the same id.</summary>
    internal static string MessageIdFor(Domain.Entities.OutboxMessage msg) => $"{msg.Id:N}@outbox.madarik";

    private static readonly TimeSpan[] MarkSentRetryDelays = [TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3)];

    /// <summary>
    /// Records the message as sent: a normal save first, and if that fails (a transient database error), a direct update of a single row (ProcessedOnUtc + the shortened content)
    /// with retry, unaffected by the entity state in memory. If every attempt fails: an error is logged and it is not counted as a send failure.
    /// </summary>
    private async Task MarkSentAsync(AppDbContext dbContext, Domain.Entities.OutboxMessage msg, string summaryJson, CancellationToken ct)
    {
        var processedAt = clock.GetUtcNow().UtcDateTime;
        try
        {
            msg.RedactContent(summaryJson);
            msg.MarkProcessed(processedAt);
            await dbContext.SaveChangesAsync(ct);
            return;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Saving outbox message {MessageId} as sent failed; retrying with a direct update.", msg.Id);
            dbContext.Entry(msg).State = EntityState.Detached;
        }

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await dbContext.OutboxMessages
                    .Where(m => m.Id == msg.Id)
                    .ExecuteUpdateAsync(set => set
                        .SetProperty(m => m.ProcessedOnUtc, processedAt)
                        .SetProperty(m => m.ContentJson, summaryJson)
                        .SetProperty(m => m.Error, (string?)null), ct);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (attempt >= MarkSentRetryDelays.Length)
                {
                    logger.LogError(ex, "Outbox message {MessageId} was sent but could not be marked as sent; it stays claimed until the lease ends.", msg.Id);
                    return;
                }

                logger.LogWarning(ex, "Direct update of outbox message {MessageId} failed (attempt {Attempt}); retrying.", msg.Id, attempt + 1);
                await Task.Delay(MarkSentRetryDelays[attempt], clock, ct);
            }
        }
    }

    /// <summary>
    /// More than one server reads the same batch: saving the claim is conditional on the RowVersion we read, so only one server succeeds
    /// and the others skip the message instead of sending the email twice.
    /// </summary>
    private async Task<bool> TryClaimAsync(AppDbContext dbContext, Domain.Entities.OutboxMessage msg, CancellationToken ct)
    {
        msg.Claim(clock.GetUtcNow().UtcDateTime.Add(ClaimLease));
        try
        {
            await dbContext.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            dbContext.Entry(msg).State = EntityState.Detached;
            logger.LogDebug("Outbox message {MessageId} was claimed by another server.", msg.Id);
            return false;
        }
    }
}
