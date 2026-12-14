using System.Text.Json;
using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Entities;
using Madarik.Domain.Events;
using Madarik.Infrastructure.BackgroundJobs;
using Madarik.Infrastructure.Persistence;
using Madarik.Infrastructure.Resilience;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>Two servers read the same batch: the email is sent only once.</summary>
public sealed class OutboxClaimTests
{
    [Fact]
    public async Task MessageClaimedByAnotherServer_IsSkipped_NotSentTwice()
    {
        var dbName = $"Madarik_Outbox_{Guid.NewGuid():N}";
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(dbName).Options;

        var email = new EmailRequestedDomainEvent("student@example.com", "Subject", "<p>Body</p>");
        var message = new OutboxMessage(nameof(EmailRequestedDomainEvent), JsonSerializer.Serialize(email));
        message.RowVersion = [1];
        await using (var seed = new AppDbContext(options))
        {
            seed.OutboxMessages.Add(message);
            await seed.SaveChangesAsync();
        }

        // The other server claims the message between this server reading the batch and saving its claim (the first SaveChanges).
        var otherServer = new ClaimFirstInterceptor(options, message.Id);
        var sender = new CountingEmailSender();
        var processor = BuildProcessor(dbName, otherServer, sender);

        await processor.ProcessPendingBatchAsync(CancellationToken.None);

        Assert.Equal(0, sender.Sent);
        await using var check = new AppDbContext(options);
        var stored = await check.OutboxMessages.SingleAsync();
        Assert.Null(stored.ProcessedOnUtc);
        Assert.Equal(0, stored.RetryCount); // the skip is not a failed attempt
    }

    [Fact]
    public async Task UnclaimedMessage_IsSentOnce_AndMarkedProcessed()
    {
        var dbName = $"Madarik_Outbox_{Guid.NewGuid():N}";
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(dbName).Options;
        await using (var seed = new AppDbContext(options))
        {
            seed.OutboxMessages.Add(new OutboxMessage(nameof(EmailRequestedDomainEvent),
                JsonSerializer.Serialize(new EmailRequestedDomainEvent("student@example.com", "Subject", "<p>Body</p>"))));
            await seed.SaveChangesAsync();
        }

        var sender = new CountingEmailSender();
        await BuildProcessor(dbName, interceptor: null, sender).ProcessPendingBatchAsync(CancellationToken.None);

        Assert.Equal(1, sender.Sent);
        await using var check = new AppDbContext(options);
        Assert.NotNull((await check.OutboxMessages.SingleAsync()).ProcessedOnUtc);
    }

    [Fact]
    public async Task SaveFailingAfterASuccessfulSend_IsNotAFailedAttempt_AndDoesNotResend()
    {
        var dbName = $"Madarik_Outbox_{Guid.NewGuid():N}";
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(dbName).Options;
        Guid id;
        await using (var seed = new AppDbContext(options))
        {
            var message = new OutboxMessage(nameof(EmailRequestedDomainEvent),
                JsonSerializer.Serialize(new EmailRequestedDomainEvent("student@example.com", "Subject", "<p>Body</p>")));
            seed.OutboxMessages.Add(message);
            await seed.SaveChangesAsync();
            id = message.Id;
        }

        var sender = new CountingEmailSender();
        // save #1 = the claim (works), save #2 = "mark as sent" (the database blips)
        await BuildProcessor(dbName, new FailNthSaveInterceptor(2), sender).ProcessPendingBatchAsync(CancellationToken.None);
        await BuildProcessor(dbName, interceptor: null, sender).ProcessPendingBatchAsync(CancellationToken.None);

        Assert.Equal(1, sender.Sent);                                   // still claimed: the next run does not send it again
        Assert.Equal($"{id:N}@outbox.madarik", Assert.Single(sender.MessageIds)); // a rare later resend would carry the same Message-ID
        await using var check = new AppDbContext(options);
        var stored = await check.OutboxMessages.SingleAsync();
        Assert.Equal(0, stored.RetryCount);                             // not recorded as a failed send
        Assert.Null(stored.Error);
    }

    [Fact]
    public async Task OutcomeSaveFailing_ForOneMessage_DoesNotStopTheRestOfTheBatch()
    {
        var dbName = $"Madarik_Outbox_{Guid.NewGuid():N}";
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(dbName).Options;
        await using (var seed = new AppDbContext(options))
        {
            // the first message is a plain domain event (acknowledged, no email); the second is an email
            var past = DateTime.UnixEpoch;
            var acknowledged = new OutboxMessage("StudentEnrolledDomainEvent", "{}");
            acknowledged.StampCreated(past);
            var email = new OutboxMessage(nameof(EmailRequestedDomainEvent),
                JsonSerializer.Serialize(new EmailRequestedDomainEvent("student@example.com", "Subject", "<p>Body</p>")));
            email.StampCreated(past.AddSeconds(1));
            seed.OutboxMessages.AddRange(acknowledged, email);
            await seed.SaveChangesAsync();
        }

        var sender = new CountingEmailSender();
        // save #1 = claim of the event (works), save #2 = its outcome (the database blips), save #3 = claim of the email
        await BuildProcessor(dbName, new FailNthSaveInterceptor(2), sender).ProcessPendingBatchAsync(CancellationToken.None);

        Assert.Equal(1, sender.Sent);
    }

    private sealed class FailNthSaveInterceptor(int n) : SaveChangesInterceptor
    {
        private int _saves;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
            => ++_saves == n
                ? throw new DbUpdateException("simulated database blip")
                : base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private static OutboxProcessorBackgroundService BuildProcessor(string dbName, IInterceptor? interceptor, IEmailSenderService sender)
    {
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(o =>
        {
            o.UseInMemoryDatabase(dbName);
            if (interceptor is not null)
                o.AddInterceptors(interceptor);
        });
        services.AddSingleton(sender);
        services.AddSingleton(new ExternalServiceCircuitBreaker());
        var provider = services.BuildServiceProvider();
        return new OutboxProcessorBackgroundService(
            provider.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System, // real clock: the mark-as-sent retry waits real delays
            NullLogger<OutboxProcessorBackgroundService>.Instance);
    }

    private sealed class ClaimFirstInterceptor(DbContextOptions<AppDbContext> options, Guid messageId) : SaveChangesInterceptor
    {
        private bool _done;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!_done)
            {
                _done = true;
                await using var other = new AppDbContext(options);
                var msg = await other.OutboxMessages.SingleAsync(m => m.Id == messageId, cancellationToken);
                msg.Claim(TimeProvider.System.GetUtcNow().UtcDateTime.AddMinutes(5));
                msg.RowVersion = [2]; // what SQL Server does on every UPDATE
                await other.SaveChangesAsync(cancellationToken);
            }
            return result;
        }
    }

    private sealed class CountingEmailSender : IEmailSenderService
    {
        public int Sent { get; private set; }

        public List<string?> MessageIds { get; } = [];

        public Task SendEmailAsync(string toEmail, string subject, string htmlBody, CancellationToken ct = default, string? messageId = null)
        {
            Sent++;
            MessageIds.Add(messageId);
            return Task.CompletedTask;
        }
    }
}
