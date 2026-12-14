using System.Diagnostics;
using System.Text.Json;
using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Entities;
using Madarik.Domain.Events;
using Madarik.Infrastructure.BackgroundJobs;
using Madarik.Infrastructure.Persistence;
using Madarik.Infrastructure.Resilience;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>The scrub is best-effort: these tests pin the shapes it is meant to hide, not a guarantee for every text.</summary>
public sealed class OutboxErrorTextTests
{
    [Fact]
    public void Scrub_EmailAddress_IsReplacedWithPlaceholder()
        => Assert.Equal("Mailbox [email] rejected", OutboxErrorText.Scrub("Mailbox student.one@example.com rejected"));

    [Fact]
    public void Scrub_UrlWithQueryAndLongKey_IsReplacedWithPlaceholders()
        => Assert.Equal("Failed [url] and key [token]",
            OutboxErrorText.Scrub("Failed https://site.test/confirm?userId=7&token=abc123 and key AbCdEfGhIjKlMnOpQrStUvWxYz0123"));

    [Fact]
    public void Scrub_UnquotedConnectionStringPassword_StopsRedactingAtTheSemicolon()
        // The value ends at ";": the leftover "Secret!" is documented behaviour, not a leak of the part before it.
        => Assert.Equal("Server=db;User Id=[redacted];Password=[redacted];Secret!;Database=x",
            OutboxErrorText.Scrub("Server=db;User Id=sa;Password=Sup3r;Secret!;Database=x"));

    [Fact]
    public void Scrub_QuotedPasswordWithSpacesAndSeparators_IsRedactedWhole()
    {
        Assert.Equal("Auth failed Password=[redacted] for sa", OutboxErrorText.Scrub("Auth failed Password=\"my secret pass\" for sa"));
        Assert.Equal("Auth failed pwd=[redacted] next", OutboxErrorText.Scrub("Auth failed pwd='a;b, c' next"));
    }

    [Fact]
    public void Scrub_PasswordAfterColonWithSpaces_IsRedactedWhole()
        => Assert.Equal("Auth failed. password=[redacted]", OutboxErrorText.Scrub("Auth failed. password: my pass"));

    [Fact]
    public void Scrub_BearerAndBasicCredentials_AreRedactedWhole()
    {
        Assert.Equal("Authorization=[redacted] rejected", OutboxErrorText.Scrub("Authorization: Bearer abc.def rejected"));
        Assert.Equal("Authorization=[redacted] rejected", OutboxErrorText.Scrub("Authorization=Basic dXNlcjpw rejected"));
    }

    [Fact]
    public void Scrub_GuidKey_IsNotTreatedAsUid()
    {
        Assert.Equal("Invalid guid: [token] value", OutboxErrorText.Scrub("Invalid guid: 3f2504e0-4f89-11d3-9a0c-0305e82c3301 value"));
        Assert.Equal("uid=[redacted] unknown", OutboxErrorText.Scrub("uid=42 unknown"));
    }

    [Fact]
    public void Scrub_HostnamesAndIpAddresses_AreReplacedWithPlaceholder()
    {
        Assert.Equal("Connection to [host] refused", OutboxErrorText.Scrub("Connection to smtp.example.com:587 refused"));
        Assert.Equal("Cannot reach [host] or [host]", OutboxErrorText.Scrub("Cannot reach 10.0.0.5:25 or 2001:db8:85a3:0:0:8a2e:370:7334"));
        Assert.Equal("Could not load System.Net.Mail", OutboxErrorText.Scrub("Could not load System.Net.Mail"));
    }

    [Fact]
    public void Scrub_LongLineWithoutAtSign_FinishesFastAndKeepsTheType()
    {
        var watch = Stopwatch.StartNew();
        var text = OutboxErrorText.From(new TimeoutException(new string('a', 200_000)));
        watch.Stop();

        Assert.Equal("TimeoutException: [token]", text);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"took {watch.Elapsed}");
    }

    [Fact]
    public void Scrub_MultiLineText_KeepsOnlyTheFirstLine()
        => Assert.Equal("SMTP 550 refused",
            OutboxErrorText.Scrub("SMTP 550 refused\r\n   at Foo.Bar() in C:\\src\\Foo.cs:line 9\nmore"));

    [Fact]
    public void From_LongText_IsCutToTheLimit()
    {
        var text = OutboxErrorText.From(new TimeoutException(string.Join(' ', Enumerable.Repeat("slow", 500))));

        Assert.Equal(OutboxErrorText.MaxLength, text.Length);
        Assert.StartsWith("TimeoutException: slow", text);
    }

    [Fact]
    public void Compose_EmptyMessage_KeepsTheExceptionType()
        => Assert.Equal("Exception", OutboxErrorText.Compose("Exception", "  "));

    [Fact]
    public async Task Processor_FailedSend_StoresTheScrubbedError()
    {
        var dbName = $"OutboxError_{Guid.NewGuid():N}";
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(dbName).Options;
        await using (var seed = new AppDbContext(options))
        {
            seed.OutboxMessages.Add(new OutboxMessage(nameof(EmailRequestedDomainEvent),
                JsonSerializer.Serialize(new EmailRequestedDomainEvent("student@example.com", "Subject", "<p>Body</p>"))));
            await seed.SaveChangesAsync();
        }

        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(dbName));
        services.AddSingleton<IEmailSenderService>(new ThrowingSender());
        services.AddSingleton(new ExternalServiceCircuitBreaker(failureThreshold: 3, breakDurationSeconds: 60));
        var processor = new OutboxProcessorBackgroundService(
            services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), TimeProvider.System,
            NullLogger<OutboxProcessorBackgroundService>.Instance);

        await processor.ProcessPendingBatchAsync(CancellationToken.None);

        await using var check = new AppDbContext(options);
        var stored = await check.OutboxMessages.SingleAsync();
        Assert.Equal("IOException: Cannot reach [host] for [email] password=[redacted]", stored.Error);
    }

    private sealed class ThrowingSender : IEmailSenderService
    {
        public Task SendEmailAsync(string toEmail, string subject, string htmlBody, CancellationToken ct = default, string? messageId = null)
            => throw new IOException("Cannot reach smtp.example.com:587 for student@example.com password=Hunter2");
    }
}
