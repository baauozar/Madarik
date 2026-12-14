using Madarik.Application.Features.Mail;
using Madarik.Domain.Entities;
using Madarik.Domain.Exceptions;
using Madarik.Infrastructure.Caching;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using static Madarik.IntegrationTests.Handlers.OfficialEmailScenario;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>
/// The composer's limits: 30 sends per hour per admin and 150 per day for the site, test
/// sends included, counted from the records under a lock that fails closed; an address with 3 dead letters is refused.
/// </summary>
public sealed class OfficialEmailLimitsHoldTests
{
    [Fact]
    public async Task The31stSendInAnHour_IsRefusedWithTheTimeToRetry_AndAudited()
    {
        await using var s = await CreateAsync();
        await s.SeedSendsAsync(SendOfficialEmailCommandHandler.PerAdminPerHour - 1);
        s.Clock.Advance(TimeSpan.FromMinutes(10));

        var draft = Standalone(to: StudentEmail);
        Assert.Equal(SendOfficialEmailOutcome.Queued, (await s.SendAsync(SendOf(draft, await s.PreviewAsync(draft)))).Outcome);

        var next = Standalone(to: StudentEmail, subject: "One more email");
        var refused = await s.SendAsync(SendOf(next, await s.PreviewAsync(next)));

        Assert.Equal(SendOfficialEmailOutcome.HourlyLimitReached, refused.Outcome);
        Assert.Equal(TimeSpan.FromMinutes(50), refused.RetryAfter);
        await using (var db = s.Database.NewContext())
        {
            Assert.Equal(SendOfficialEmailCommandHandler.PerAdminPerHour, await db.OfficialEmails.CountAsync());
            Assert.Equal(1, await db.OutboxMessages.CountAsync());
            var audit = await db.AdminAuditLogs.SingleAsync(a => a.ActionName == "Mail.Refused");
            Assert.Contains("One more email", audit.Details, StringComparison.Ordinal);
        }

        // The limit is per admin: another admin still sends, and the first sends again once the hour has passed.
        var other = await s.PreviewAsync(next, TestUser.Admin("admin-b"));
        Assert.Equal(SendOfficialEmailOutcome.Queued, (await s.SendAsync(SendOf(next, other), TestUser.Admin("admin-b"))).Outcome);
        s.Clock.Advance(TimeSpan.FromMinutes(51));
        var later = await s.PreviewAsync(next);
        Assert.Equal(SendOfficialEmailOutcome.Queued, (await s.SendAsync(SendOf(next, later))).Outcome);
    }

    [Fact]
    public async Task The151stSendInADay_IsRefused_TestSendsIncluded()
    {
        await using var s = await CreateAsync();
        // 150 records by five admins, a third of them test sends, spread so no admin is near the hourly limit.
        for (var admin = 0; admin < 5; admin++)
        {
            await s.SeedSendsAsync(20, $"seed-admin-{admin}");
            await s.SeedSendsAsync(10, $"seed-admin-{admin}", isTest: true);
            s.Clock.Advance(TimeSpan.FromHours(2));
        }

        var draft = Standalone(to: StudentEmail);
        var refused = await s.SendAsync(SendOf(draft, await s.PreviewAsync(draft)));

        Assert.Equal(SendOfficialEmailOutcome.DailyLimitReached, refused.Outcome);
        Assert.Equal(TimeSpan.FromHours(14), refused.RetryAfter);
        await using (var db = s.Database.NewContext())
            Assert.Equal(0, await db.OutboxMessages.CountAsync());

        // A test send is refused by the same count.
        var test = await s.SendAsync(SendOf(draft, await s.PreviewAsync(draft), isTest: true));
        Assert.Equal(SendOfficialEmailOutcome.DailyLimitReached, test.Outcome);

        s.Clock.Advance(TimeSpan.FromHours(14));
        Assert.Equal(SendOfficialEmailOutcome.Queued, (await s.SendAsync(SendOf(draft, await s.PreviewAsync(draft)))).Outcome);
    }

    [Fact]
    public async Task WhenTheThrottleStoreIsDown_TheSendIsRefused()
    {
        await using var s = await CreateAsync();
        var draft = Standalone(to: StudentEmail);
        var preview = await s.PreviewAsync(draft);
        s.Throttle = new DistributedRequestThrottle(new UnreachableCache(), s.Clock, NullLogger<DistributedRequestThrottle>.Instance);

        await Assert.ThrowsAsync<BusinessRuleException>(() => s.SendAsync(SendOf(draft, preview)));

        await using var db = s.Database.NewContext();
        Assert.Equal(0, await db.OfficialEmails.CountAsync());
        Assert.Equal(0, await db.OutboxMessages.CountAsync());
    }

    [Fact]
    public async Task AnAddressWithThreeDeadLetters_IsRefused_AndTwoAreNotEnough()
    {
        await using var s = await CreateAsync();
        await DeadLettersAsync(s, 2);
        var draft = Standalone(to: StudentEmail);
        Assert.Equal(SendOfficialEmailOutcome.Queued, (await s.SendAsync(SendOf(draft, await s.PreviewAsync(draft)))).Outcome);

        await DeadLettersAsync(s, 1);
        var refused = await s.SendAsync(SendOf(draft, await s.PreviewAsync(draft)));

        Assert.Equal(SendOfficialEmailOutcome.RecipientBlocked, refused.Outcome);
        await using var db = s.Database.NewContext();
        Assert.Equal(1, await db.OfficialEmails.CountAsync());
        Assert.Contains(await db.AdminAuditLogs.Select(a => a.Details).ToListAsync(), d => d.Contains("blocked recipient", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DeadLettersOlderThan30Days_DoNotBlockTheAddress()
    {
        await using var s = await CreateAsync();
        await DeadLettersAsync(s, 3);
        s.Clock.Advance(SendOfficialEmailCommandHandler.DeadLetterWindow + TimeSpan.FromMinutes(1));

        var draft = Standalone(to: StudentEmail);
        Assert.Equal(SendOfficialEmailOutcome.Queued, (await s.SendAsync(SendOf(draft, await s.PreviewAsync(draft)))).Outcome);
    }

    private static async Task DeadLettersAsync(OfficialEmailScenario s, int count)
    {
        await using var db = s.Database.NewContext();
        for (var i = 0; i < count; i++)
        {
            var mail = new OutboxMessage("EmailRequestedDomainEvent", "{}", recipient: StudentEmail);
            for (var attempt = 0; attempt < 5; attempt++)
                mail.RecordFailure("550 mailbox unavailable", TestClock.NowUtc);
            db.OutboxMessages.Add(mail);
        }

        await db.SaveChangesAsync();
    }
}
