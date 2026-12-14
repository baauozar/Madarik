using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Infrastructure.BackgroundJobs;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// F10: anyone can sign up with any address, and a sign-up that was never activated held it forever. Housekeeping deletes
/// such records after a week, and only records that hold nothing else (an erased account is also unconfirmed and keeps
/// its orders; a teaching application points at its account with a Restrict key).
/// </summary>
public sealed class UnactivatedSignupsLetGoOfTheirAddressTests
{
    [Fact]
    public async Task AWeekOldSignupNeverActivated_IsDeleted_AndNothingElse()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var now = new DateTime(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc);
        var old = now.AddDays(-8);
        await using (var db = database.NewContext())
        {
            db.Users.AddRange(
                User("squat", confirmed: false, old),
                User("recent", confirmed: false, now.AddDays(-2)),
                User("active", confirmed: true, old),
                User("erased", confirmed: false, old, passwordHash: null),
                User("applied", confirmed: false, old));
            // An application an admin decided is a record worth keeping, so its account stays.
            var decided = new InstructorApplication("applied", "A", "أ", "T", "ل", "B", "ن");
            decided.Reject("admin", "Not now", old);
            db.InstructorApplications.Add(decided);
            await db.SaveChangesAsync();
        }

        await using (var db = database.NewContext())
            Assert.Equal(1, await DatabaseHousekeepingBackgroundService.ExpireUnconfirmedSignupsAsync(db, now - DatabaseHousekeepingBackgroundService.UnconfirmedSignupLifetime, default));

        await using (var db = database.NewContext())
            Assert.Equal(["active", "applied", "erased", "recent"], (await db.Users.Select(u => u.Id).ToListAsync()).Order());
    }

    /// <summary>
    /// SEC-12: the expiry skipped any account with an application, even a withdrawn (soft-deleted) one, so a takeover's
    /// withdrawn application held the address forever. A pending application cannot be approved without a confirmed
    /// mailbox either: both go with the account, in one transaction.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnconfirmedSignupWithWithdrawnApplication_ExpiresAfterAWeek(bool withdrawn)
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var now = new DateTime(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc);
        await using (var db = database.NewContext())
        {
            db.Users.AddRange(User("squat", confirmed: false, now.AddDays(-8)), User("recent", confirmed: false, now.AddDays(-2)));
            db.InstructorApplications.AddRange(
                new InstructorApplication("squat", "A", "أ", "T", "ل", "B", "ن"),
                new InstructorApplication("recent", "R", "ر", "T", "ل", "B", "ن"));
            await db.SaveChangesAsync();
        }

        if (withdrawn)
        {
            await using var db = database.NewContext();
            db.InstructorApplications.Remove(await db.InstructorApplications.SingleAsync(a => a.ApplicantUserId == "squat"));
            await db.SaveChangesAsync();
        }

        await using (var db = database.NewContext())
            Assert.Equal(1, await DatabaseHousekeepingBackgroundService.ExpireUnconfirmedSignupsAsync(db, now - DatabaseHousekeepingBackgroundService.UnconfirmedSignupLifetime, default));

        await using (var db = database.NewContext())
        {
            Assert.Equal(["recent"], await db.Users.Select(u => u.Id).ToListAsync());
            Assert.Equal(["recent"], await db.InstructorApplications.IgnoreQueryFilters().Select(a => a.ApplicantUserId).ToListAsync());
        }
    }

    /// <summary>
    /// A repeated sign-up replaced the account's password and mailed a new activation link, but housekeeping still counted
    /// the week from the first sign-up: the account could be deleted while that link was live.
    /// </summary>
    [Fact]
    public async Task ARecentlyRepeatedSignup_IsNotPurgedUnderItsLiveLink()
    {
        var (database, host, identity, now) = await ArrangeAsync(firstSignupAgo: TimeSpan.FromDays(7) - TimeSpan.FromMinutes(30));

        Assert.True(await identity.ReplaceUnconfirmedSignupAsync(host.User.Id, "Second-Harbor-4822!", "Sara", "سارة", now));
        Assert.NotNull(await identity.CreateEmailConfirmationCodeAsync(host.User.Id));

        Assert.Equal(0, await ExpireAtAsync(database, now + AccountLinkRules.Lifetime));
        Assert.Equal(1, await ExpireAtAsync(database, now + DatabaseHousekeepingBackgroundService.UnconfirmedSignupLifetime + TimeSpan.FromMinutes(1)));
    }

    /// <summary>A resend or a reset link mailed at the end of the week keeps the account until that link has expired, and no longer.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALinkMailedAtTheEndOfTheWeek_KeepsItsAccountUntilTheLinkExpires(bool reset)
    {
        var (database, host, identity, now) = await ArrangeAsync(firstSignupAgo: TimeSpan.FromDays(7) - TimeSpan.FromMinutes(30));

        Assert.NotNull(reset
            ? await identity.CreatePasswordResetCodeAsync(host.User.Id)
            : await identity.CreateEmailConfirmationCodeAsync(host.User.Id));

        Assert.Equal(0, await ExpireAtAsync(database, now + AccountLinkRules.Lifetime - TimeSpan.FromMinutes(1)));
        Assert.Equal(1, await ExpireAtAsync(database, now + AccountLinkRules.Lifetime + TimeSpan.FromMinutes(1)));
    }

    /// <summary>
    /// SEC-15: the purge deleted applications before their accounts while a takeover saved the account before its
    /// applications, so the two could deadlock. On SQL Server the purge now takes the expiring account rows first, with
    /// update locks held to the end of its transaction.
    /// </summary>
    [Fact]
    public void ThePurge_LocksTheExpiringAccountsBeforeTouchingTheirApplications()
    {
        using var services = new ServiceCollection().AddDataProtection().Services
            .AddDbContext<AppDbContext>(o => o.UseSqlServer("Server=unused;Database=unused"))
            .BuildServiceProvider();
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var sql = DatabaseHousekeepingBackgroundService.LockExpiringSignupIds(db, new DateTime(2026, 12, 4, 0, 0, 0, DateTimeKind.Utc)).ToQueryString();

        Assert.Contains("WITH (UPDLOCK, ROWLOCK, INDEX(1))", sql, StringComparison.Ordinal);
        Assert.Contains("[EmailConfirmed] = CAST(0 AS bit)", sql, StringComparison.Ordinal);
    }

    /// <summary>
    /// SEC-15: only accounts that still match once locked are deleted: an account taken over in the meantime has a fresh
    /// sign-up time and stays, with its applications.
    /// </summary>
    [Fact]
    public async Task AnAccountTakenOverBeforeThePurgeRuns_IsKeptWithItsApplication()
    {
        var (database, host, identity, now) = await ArrangeAsync(firstSignupAgo: TimeSpan.FromDays(8));
        var own = new InstructorApplication(host.User.Id, "Sara", "سارة", "Data engineer", "مهندسة بيانات", "Ten years.", "عشر سنوات.");

        Assert.True(await identity.ReplaceUnconfirmedSignupAsync(host.User.Id, "Second-Harbor-4822!", "Sara", "سارة", now, own));

        Assert.Equal(0, await ExpireAtAsync(database, now));
        await using var check = database.NewContext();
        Assert.Equal([host.User.Id], await check.Users.Select(u => u.Id).ToListAsync());
        Assert.Single(await check.InstructorApplications.ToListAsync());
    }

    private static async Task<(SqliteTestDatabase Database, IdentityTestHost Host, IdentityRegistrationService Identity, DateTime Now)> ArrangeAsync(TimeSpan firstSignupAgo)
    {
        var clock = TestClock.New();
        var database = await SqliteTestDatabase.CreateAsync(clock);
        var host = await IdentityTestHost.CreateAsync("First-Harbor-4821!", emailConfirmed: false, signedIn: false, clock: clock, sqlite: database);
        host.User.CreatedAtUtc = TestClock.NowUtc - firstSignupAgo;
        Assert.True((await host.Users.UpdateAsync(host.User)).Succeeded);
        return (database, host, host.Registration(clock), TestClock.NowUtc);
    }

    private static async Task<int> ExpireAtAsync(SqliteTestDatabase database, DateTime housekeepingRunsAtUtc)
    {
        await using var db = database.NewContext();
        return await DatabaseHousekeepingBackgroundService.ExpireUnconfirmedSignupsAsync(
            db, housekeepingRunsAtUtc - DatabaseHousekeepingBackgroundService.UnconfirmedSignupLifetime, default);
    }

    private static ApplicationUser User(string id, bool confirmed, DateTime createdAtUtc, string? passwordHash = "hash")
        => new()
        {
            Id = id,
            UserName = id + "@test.local",
            NormalizedUserName = (id + "@test.local").ToUpperInvariant(),
            Email = id + "@test.local",
            NormalizedEmail = (id + "@test.local").ToUpperInvariant(),
            EmailConfirmed = confirmed,
            PasswordHash = passwordHash,
            CreatedAtUtc = createdAtUtc,
            FullNameEn = id,
            FullNameAr = id
        };
}
