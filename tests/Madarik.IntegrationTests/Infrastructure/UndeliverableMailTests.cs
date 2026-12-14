using System.Text.Json;
using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Entities;
using Madarik.Domain.Events;
using Madarik.Infrastructure.BackgroundJobs;
using Madarik.Infrastructure.Email;
using Madarik.Infrastructure.Persistence;
using Madarik.Infrastructure.Resilience;
using Madarik.IntegrationTests.TestDoubles;
using MailKit.Net.Smtp;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MimeKit;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// A refused recipient or a malformed address counted against the SMTP circuit breaker: three mistyped sign-up addresses
/// opened it for a minute and held every other mail, password resets included, and each bad address was retried five times.
/// </summary>
public sealed class UndeliverableMailTests
{
    [Fact]
    public async Task RecipientRefusals_DoNotOpenTheBreaker_AndResetTheCount()
    {
        var breaker = new ExternalServiceCircuitBreaker(failureThreshold: 3, breakDurationSeconds: 60);
        static bool ServiceFault(Exception ex) => ex is not PermanentDeliveryException;

        await Assert.ThrowsAsync<IOException>(() => breaker.ExecuteAsync(_ => throw new IOException("smtp down"), default, ServiceFault));
        await Assert.ThrowsAsync<IOException>(() => breaker.ExecuteAsync(_ => throw new IOException("smtp down"), default, ServiceFault));
        for (var i = 0; i < 5; i++)
            await Assert.ThrowsAsync<PermanentDeliveryException>(() => breaker.ExecuteAsync(_ => throw new PermanentDeliveryException("550"), default, ServiceFault));
        await Assert.ThrowsAsync<IOException>(() => breaker.ExecuteAsync(_ => throw new IOException("smtp down"), default, ServiceFault));

        Assert.False(breaker.IsCircuitOpen);   // the refusals showed the server answering: the count started again
    }

    [Fact]
    public async Task AMalformedAddress_IsRefusedBeforeSmtp()
    {
        var sender = new MailKitEmailSenderService(
            Options.Create(new EmailOptions { User = "user", Password = "secret", Host = "smtp.invalid" }),
            new ProductionHost(), new ExternalServiceCircuitBreaker(), NullLogger<MailKitEmailSenderService>.Instance, TimeProvider.System,
            new RecordingSmtp());

        await Assert.ThrowsAsync<PermanentDeliveryException>(() => sender.SendEmailAsync("student@@example.com", "Subject", "<p>Body</p>"));
    }

    [Fact]
    public async Task UndeliverableMail_IsADeadLetterAtOnce_AndTheRestOfTheBatchIsSent()
    {
        var dbName = $"Undeliverable_{Guid.NewGuid():N}";
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(dbName).Options;
        await using (var seed = new AppDbContext(options))
        {
            foreach (var to in new[] { "gone1@example.com", "gone2@example.com", "gone3@example.com", "reset@example.com" })
                seed.OutboxMessages.Add(new OutboxMessage(nameof(EmailRequestedDomainEvent),
                    JsonSerializer.Serialize(new EmailRequestedDomainEvent(to, "Subject", "<p>Body</p>"))));
            await seed.SaveChangesAsync();
        }

        var breaker = new ExternalServiceCircuitBreaker(failureThreshold: 3, breakDurationSeconds: 60);
        var sender = new RefusingSender(breaker);
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(dbName));
        services.AddSingleton<IEmailSenderService>(sender);
        services.AddSingleton(breaker);
        var processor = new OutboxProcessorBackgroundService(
            services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), TimeProvider.System,
            NullLogger<OutboxProcessorBackgroundService>.Instance);

        await processor.ProcessPendingBatchAsync(CancellationToken.None);

        Assert.False(breaker.IsCircuitOpen);
        Assert.Equal(["reset@example.com"], sender.Delivered);
        await using var check = new AppDbContext(options);
        var stored = await check.OutboxMessages.ToListAsync();
        Assert.Equal(3, stored.Count(m => m.IsDeadLetter && m.RetryCount == 1));
        Assert.Single(stored, m => m.ProcessedOnUtc is not null);
    }

    /// <summary>Goes through the breaker the way MailKitEmailSenderService does; addresses starting "gone" are refused.</summary>
    private sealed class RefusingSender(ExternalServiceCircuitBreaker breaker) : IEmailSenderService
    {
        public List<string> Delivered { get; } = [];

        public Task SendEmailAsync(string toEmail, string subject, string htmlBody, CancellationToken ct = default, string? messageId = null)
            => breaker.ExecuteAsync(_ =>
            {
                if (toEmail.StartsWith("gone", StringComparison.Ordinal))
                    throw new PermanentDeliveryException("550 mailbox unavailable");
                Delivered.Add(toEmail);
                return Task.CompletedTask;
            }, ct, isServiceFault: ex => ex is not PermanentDeliveryException);
    }

    private sealed class ProductionHost : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "Madarik.WebUI";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    [Theory]
    [InlineData(SmtpStatusCode.MailboxBusy, false)]                  // 450: try again
    [InlineData(SmtpStatusCode.ErrorInProcessing, false)]            // 451: greylisting, "try again later"
    [InlineData(SmtpStatusCode.InsufficientStorage, false)]          // 452: too many recipients for now
    [InlineData(SmtpStatusCode.MailboxUnavailable, true)]            // 550: no such mailbox
    [InlineData(SmtpStatusCode.UserNotLocalTryAlternatePath, true)]  // 551
    public void OnlyA5xxRecipientRefusal_IsFinal(SmtpStatusCode status, bool permanent)
    {
        var refusal = new SmtpCommandException(SmtpErrorCode.RecipientNotAccepted, status, new MailboxAddress("", "x@test.local"), "refused");
        Assert.Equal(permanent, MailKitEmailSenderService.IsPermanentRefusal(refusal));
    }

    [Fact]
    public void OtherCommandErrors_AreNeverFinal()
        => Assert.False(MailKitEmailSenderService.IsPermanentRefusal(
            new SmtpCommandException(SmtpErrorCode.MessageNotAccepted, SmtpStatusCode.TransactionFailed, "refused")));
}
