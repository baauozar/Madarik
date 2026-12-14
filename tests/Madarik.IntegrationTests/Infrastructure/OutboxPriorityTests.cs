using System.Diagnostics;
using System.Text.Json;
using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Domain.Events;
using Madarik.Infrastructure.BackgroundJobs;
using Madarik.Infrastructure.Persistence;
using Madarik.Infrastructure.Resilience;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// Security mail (confirmation, reset, email change...) waited behind a large announcement batch: 20 mails every 15 s,
/// oldest first. Now High goes first and a full batch is followed by the next one at once.
/// </summary>
public sealed class OutboxPriorityTests
{
    private static readonly int Batch = OutboxProcessorBackgroundService.BatchSize;

    private sealed class RecordingSender(ExternalServiceCircuitBreaker? breaker = null, string? failFor = null) : IEmailSenderService
    {
        private readonly object _gate = new();
        private readonly List<string> _attempts = [];

        public IReadOnlyList<string> Attempts { get { lock (_gate) return [.. _attempts]; } }

        public async Task SendEmailAsync(string toEmail, string subject, string htmlBody, CancellationToken ct = default, string? messageId = null)
        {
            lock (_gate)
                _attempts.Add(toEmail);

            if (breaker is not null)
                await breaker.ExecuteAsync(_ => Task.FromException(new InvalidOperationException("SMTP down")), ct);
            else if (toEmail == failFor)
                throw new InvalidOperationException("Mailbox unavailable");
        }
    }

    private static OutboxMessage Mail(string to, DateTime occurredOn, OutboxPriority priority = OutboxPriority.Normal)
    {
        var message = new OutboxMessage(nameof(EmailRequestedDomainEvent),
            JsonSerializer.Serialize(new EmailRequestedDomainEvent(to, "Subject", "<p>Body</p>")), priority);
        message.StampCreated(occurredOn);
        return message;
    }

    private static async Task<string> SeedAsync(params OutboxMessage[] messages)
    {
        var dbName = $"Outbox_{Guid.NewGuid():N}";
        await using var seed = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(dbName).Options);
        seed.OutboxMessages.AddRange(messages);
        await seed.SaveChangesAsync();
        return dbName;
    }

    private static OutboxProcessorBackgroundService Processor(string dbName, IEmailSenderService sender, TimeProvider clock, ExternalServiceCircuitBreaker? breaker = null)
    {
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(dbName));
        services.AddSingleton(sender);
        services.AddSingleton(breaker ?? new ExternalServiceCircuitBreaker(clock: clock));
        return new OutboxProcessorBackgroundService(
            services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), clock,
            NullLogger<OutboxProcessorBackgroundService>.Instance);
    }

    private static IEnumerable<OutboxMessage> Announcements(int count, DateTime from)
        => Enumerable.Range(0, count).Select(i => Mail($"student{i}@example.com", from.AddSeconds(i)));

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), "The outbox loop did not get there in time.");
            await Task.Delay(20);
        }
    }

    [Fact]
    public async Task SecurityMail_IsSentBeforeOlderNormalMail()
    {
        var clock = TestClock.New();
        var past = TestClock.NowUtc.AddHours(-1);
        var dbName = await SeedAsync([
            .. Announcements(Batch + 5, past),
            Mail("reset@example.com", TestClock.NowUtc, OutboxPriority.High)]);
        var sender = new RecordingSender();

        var outcome = await Processor(dbName, sender, clock).ProcessPendingBatchAsync(CancellationToken.None);

        Assert.Equal("reset@example.com", sender.Attempts[0]);
        Assert.Equal(Batch, outcome.Taken);
        Assert.Equal("student0@example.com", sender.Attempts[1]);   // then oldest first
    }

    [Fact]
    public async Task FailedSecurityMail_IsBackedOff_AndDoesNotBlockTheQueue()
    {
        var clock = TestClock.New();
        var dbName = await SeedAsync(
            Mail("broken@example.com", TestClock.NowUtc, OutboxPriority.High),
            Mail("student@example.com", TestClock.NowUtc.AddMinutes(-5)));
        var sender = new RecordingSender(failFor: "broken@example.com");
        var processor = Processor(dbName, sender, clock);

        await processor.ProcessPendingBatchAsync(CancellationToken.None);
        await processor.ProcessPendingBatchAsync(CancellationToken.None);

        Assert.Equal(new[] { "broken@example.com", "student@example.com" }, sender.Attempts);
        await using var check = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(dbName).Options);
        var broken = await check.OutboxMessages.SingleAsync(m => m.Priority == OutboxPriority.High);
        Assert.Equal(1, broken.RetryCount);
        Assert.True(broken.NextAttemptAtUtc > TestClock.NowUtc);
    }

    [Fact]
    public async Task FullBatch_IsFollowedByAnotherWithoutWaiting()
    {
        var clock = TestClock.New();
        var total = Batch * 2 + 5;
        var dbName = await SeedAsync([.. Announcements(total, TestClock.NowUtc.AddHours(-1))]);
        var sender = new RecordingSender();
        using var stop = new CancellationTokenSource();

        var loop = Processor(dbName, sender, clock).RunAsync(stop.Token);
        clock.Advance(OutboxProcessorBackgroundService.StartDelay);   // the only time that passes

        await WaitUntilAsync(() => sender.Attempts.Count == total);
        await stop.CancelAsync();
        await loop;

        Assert.Equal(total, sender.Attempts.Distinct().Count());
    }

    [Fact]
    public async Task OpenCircuit_OrNothingClaimed_WaitsForTheNextTick()
    {
        // Loop level: SMTP fails, the circuit opens after three failures, and the rest of the full queue waits.
        var clock = TestClock.New();
        var breaker = new ExternalServiceCircuitBreaker(failureThreshold: 3, clock: clock);
        var dbName = await SeedAsync([.. Announcements(Batch * 2, TestClock.NowUtc.AddHours(-1))]);
        var sender = new RecordingSender(breaker);
        using var stop = new CancellationTokenSource();

        var loop = Processor(dbName, sender, clock, breaker).RunAsync(stop.Token);
        clock.Advance(OutboxProcessorBackgroundService.StartDelay);
        await WaitUntilAsync(() => sender.Attempts.Count == 3);
        await Task.Delay(300);   // real time, fake clock still: a loop that did not wait would try again here

        Assert.Equal(3, sender.Attempts.Count);
        await stop.CancelAsync();
        await loop;

        // The decision itself: again at once only for a full batch with progress and a closed circuit.
        Assert.True(new OutboxProcessorBackgroundService.BatchOutcome(Batch, 1, StoppedByCircuit: false).RunAgainAtOnce);
        Assert.False(new OutboxProcessorBackgroundService.BatchOutcome(Batch, 0, StoppedByCircuit: false).RunAgainAtOnce);   // all claimed elsewhere
        Assert.False(new OutboxProcessorBackgroundService.BatchOutcome(Batch, Batch, StoppedByCircuit: true).RunAgainAtOnce);
        Assert.False(new OutboxProcessorBackgroundService.BatchOutcome(Batch - 1, Batch - 1, StoppedByCircuit: false).RunAgainAtOnce);
    }

    private static IEnumerable<OutboxMessage> SignupMails(int count, DateTime from)
        => Enumerable.Range(0, count).Select(i => Mail($"signup{i}@example.com", from.AddSeconds(i), OutboxPriority.High));

    [Fact]
    public async Task HighMailFlood_LeavesTheReservedSeatsToNormalMail()
    {
        var clock = TestClock.New();
        var dbName = await SeedAsync([
            .. SignupMails(Batch * 3, TestClock.NowUtc.AddMinutes(-10)),
            .. Announcements(Batch, TestClock.NowUtc.AddHours(-1))]);
        var sender = new RecordingSender();

        var outcome = await Processor(dbName, sender, clock).ProcessPendingBatchAsync(CancellationToken.None);

        var reserve = OutboxProcessorBackgroundService.NormalReserve;
        Assert.Equal(Batch, outcome.Taken);
        Assert.Equal(Batch - reserve, sender.Attempts.Count(a => a.StartsWith("signup", StringComparison.Ordinal)));
        Assert.Equal(
            Enumerable.Range(0, reserve).Select(i => $"student{i}@example.com"),
            sender.Attempts.Where(a => a.StartsWith("student", StringComparison.Ordinal)));
        Assert.StartsWith("signup", sender.Attempts[0], StringComparison.Ordinal);   // High still goes first
    }

    [Fact]
    public async Task EmptySeats_GoToTheOtherPriority()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(await SeedAsync([
                .. SignupMails(Batch, TestClock.NowUtc.AddMinutes(-10)),
                .. Announcements(2, TestClock.NowUtc.AddHours(-1))])).Options);
        var fewNormal = await OutboxProcessorBackgroundService.TakeDueBatchAsync(db, TestClock.NowUtc, default);
        Assert.Equal((Batch - 2, 2), (fewNormal.Count(m => m.Priority == OutboxPriority.High), fewNormal.Count(m => m.Priority == OutboxPriority.Normal)));

        await using var onlyNormal = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(await SeedAsync([.. Announcements(Batch + 3, TestClock.NowUtc.AddHours(-1))])).Options);
        Assert.Equal(Batch, (await OutboxProcessorBackgroundService.TakeDueBatchAsync(onlyNormal, TestClock.NowUtc, default)).Count);

        await using var onlyHigh = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(await SeedAsync([.. SignupMails(Batch + 3, TestClock.NowUtc.AddMinutes(-10))])).Options);
        Assert.Equal(Batch, (await OutboxProcessorBackgroundService.TakeDueBatchAsync(onlyHigh, TestClock.NowUtc, default)).Count);
    }

    [Fact]
    public async Task Health_IsDegraded_WhenTheOldestNormalMailIsLate()
    {
        var late = TestClock.NowUtc - OutboxBacklogHealthCheck.MaxPendingAge - TimeSpan.FromMinutes(5);
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(await SeedAsync(
                Mail("student@example.com", late),
                Mail("fresh@example.com", TestClock.NowUtc.AddMinutes(-1), OutboxPriority.High))).Options);

        var result = await new OutboxBacklogHealthCheck(db, TestClock.New()).CheckHealthAsync(new(), default);

        Assert.Equal(Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Degraded, result.Status);
        Assert.Equal(20, result.Data["oldestNormalPendingMinutes"]);
        Assert.Contains("Normal mail late", result.Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Health_IsHealthy_WhenNormalMailIsRecent()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(await SeedAsync(Mail("student@example.com", TestClock.NowUtc.AddMinutes(-3)))).Options);

        var result = await new OutboxBacklogHealthCheck(db, TestClock.New()).CheckHealthAsync(new(), default);

        Assert.Equal(Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Healthy, result.Status);
        Assert.Equal(3, result.Data["oldestNormalPendingMinutes"]);
    }

    [Fact]
    public async Task BatchOutcome_ReportsTakenClaimedAndCircuit()
    {
        var clock = TestClock.New();
        var breaker = new ExternalServiceCircuitBreaker(failureThreshold: 1, clock: clock);
        var dbName = await SeedAsync([.. Announcements(3, TestClock.NowUtc.AddHours(-1))]);

        var outcome = await Processor(dbName, new RecordingSender(breaker), clock, breaker).ProcessPendingBatchAsync(CancellationToken.None);

        Assert.Equal(new OutboxProcessorBackgroundService.BatchOutcome(3, 1, StoppedByCircuit: true), outcome);
    }
}
