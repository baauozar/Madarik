// Self-service sign-up handlers (caps, network seats, per-recipient email limits), the injected clock and coupon previews.
// Email confirmation and password reset are in AccountRecoveryHandlerTests.
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Account;
using Madarik.Application.Features.Admin;
using Madarik.Application.Features.Checkout;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Caching;
using Madarik.Infrastructure.Persistence;
using Madarik.Infrastructure.Security;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Xunit;
using FakeIdentity = Madarik.IntegrationTests.TestDoubles.FakeIdentityRegistration;

namespace Madarik.IntegrationTests.Handlers;

public sealed class AccountAndCouponHandlerTests
{
    private sealed class FakeActivityLogger : IActivityLogger
    {
        public List<string> Actions { get; } = [];
        public Task LogAsync(string action, string targetEntity, string targetId, string details, CancellationToken ct = default, string? actorUserId = null, string? actorEmail = null)
        { Actions.Add(action); return Task.CompletedTask; }
        public Task StageAsync(string action, string targetEntity, string targetId, string details, CancellationToken ct = default, string? actorUserId = null, string? actorEmail = null)
        { Actions.Add(action); return Task.CompletedTask; }
    }

    private static AppDbContext NewDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"R23_{Guid.NewGuid():N}").Options);

    private const string Base = "https://academy.test";

    // ═══════════ IRequestThrottle ═══════════

    [Fact]
    public async Task Throttle_BlocksWithinWindow_AllowsAfterWindowOrRelease()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        IDistributedCache cache = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));
        var throttle = new DistributedRequestThrottle(cache, clock, NullLogger<DistributedRequestThrottle>.Instance);
        var window = TimeSpan.FromSeconds(10);

        Assert.True((await throttle.TryAcquireAsync("k", window)).Acquired);

        clock.Advance(TimeSpan.FromSeconds(4));
        var blocked = await throttle.TryAcquireAsync("k", window);
        Assert.False(blocked.Acquired);
        Assert.Equal(6, blocked.RetryAfterSeconds);

        Assert.True((await throttle.TryAcquireAsync("other-key", window)).Acquired);

        clock.Advance(TimeSpan.FromSeconds(7));
        Assert.True((await throttle.TryAcquireAsync("k", window)).Acquired);

        await throttle.ReleaseAsync("k");
        Assert.True((await throttle.TryAcquireAsync("k", window)).Acquired);
    }

    // ═══════════ Registration ═══════════

    [Fact]
    public async Task Register_CreatesAccount_QueuesActivationEmail_AndTeachingApplication()
    {
        var db = NewDb();
        var identity = new FakeIdentity();
        var logger = new FakeActivityLogger();
        var handler = new RegisterAccountCommandHandler(identity, db, logger, BlankUserDirectory.Instance, UnlimitedThrottle.Instance, TestClock.New(), Signups.Open, NullLogger<RegisterAccountCommandHandler>.Instance, TestNetworkKeys.Instance, TestEmailKeys.Instance);

        var result = await handler.Handle(new RegisterAccountCommand(
            "  new@academy.test ", "Passw0rd!", " Sara ", null,
            new TeachingApplicationInput("Engineer", null, "Ten years building systems.", null), Base, true), default);

        Assert.True(result.Succeeded);
        Assert.True(result.AppliedToTeach);
        Assert.Equal("new@academy.test", result.Email);

        var application = Assert.Single(db.InstructorApplications);
        Assert.Equal("Sara", application.FullNameAr); // an empty Arabic name takes the English one
        var mail = Assert.Single(db.OutboxMessages);
        Assert.Contains($"{Base}/account/confirm-email?userId=", mail.ContentJson);
        Assert.Contains("Account.Registered", logger.Actions);
    }

    /// <summary>
    /// The resend form takes its address's seat before looking the address up. Shared with the sign-up's activation mail,
    /// that seat let a stranger who posted "resend" for an address with no account yet silence the activation link of the
    /// sign-up that followed (the page still said a link was sent). Resend has a seat of its own.
    /// </summary>
    [Fact]
    public async Task AResendForAnAddressWithNoAccountYet_DoesNotSilenceTheSignUpsActivationMail()
    {
        var db = NewDb();
        var identity = new FakeIdentity();
        var clock = TestClock.New();
        var throttle = new DistributedRequestThrottle(new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())), clock,
            NullLogger<DistributedRequestThrottle>.Instance);

        Assert.False(await new ResendEmailConfirmationCommandHandler(identity, db, throttle, TestEmailKeys.Instance)
            .Handle(new ResendEmailConfirmationCommand("victim@academy.test", Base), default));
        var result = await new RegisterAccountCommandHandler(identity, db, new FakeActivityLogger(), BlankUserDirectory.Instance, throttle, clock,
                Signups.Open, NullLogger<RegisterAccountCommandHandler>.Instance, TestNetworkKeys.Instance, TestEmailKeys.Instance)
            .Handle(new RegisterAccountCommand("victim@academy.test", "Passw0rd!", "Sara", null, null, Base, true), default);

        Assert.True(result.Succeeded);
        Assert.Contains($"{Base}/account/confirm-email?userId=", Assert.Single(db.OutboxMessages).ContentJson);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Register_HourlyCapOnUnconfirmedAccounts_RefusesNewAndExistingEmailsAlike(bool existingEmail)
    {
        var db = NewDb();
        var identity = new FakeIdentity();
        if (existingEmail)
            identity.Users["taken@academy.test"] = (new IdentityUserSummary("u1", "taken@academy.test", "T", "T"), true);
        // 3 unconfirmed accounts this hour, the oldest 20 minutes ago: a seat frees in 40 minutes.
        identity.RecentUnconfirmed = new UnconfirmedSignups(3, TestClock.NowUtc.AddMinutes(-20));
        var handler = new RegisterAccountCommandHandler(identity, db, new FakeActivityLogger(), BlankUserDirectory.Instance,
            UnlimitedThrottle.Instance, TestClock.New(), Signups.CappedAt(3), NullLogger<RegisterAccountCommandHandler>.Instance, TestNetworkKeys.Instance, TestEmailKeys.Instance);

        var result = await handler.Handle(new RegisterAccountCommand(
            existingEmail ? "taken@academy.test" : "new@academy.test", "Passw0rd!", "Sara", null, null, Base, true), default);

        Assert.False(result.Succeeded);
        Assert.Equal(40 * 60, result.PausedForSeconds);
        Assert.Equal(TestClock.NowUtc.AddHours(-1), identity.AskedSince);
        Assert.Empty(db.OutboxMessages);
        Assert.False(identity.Users.ContainsKey("new@academy.test"));
        Assert.Equal(0, identity.HashCostCalls);
    }

    [Fact]
    public async Task Register_BelowTheHourlyCap_CreatesTheAccount()
    {
        var db = NewDb();
        var identity = new FakeIdentity { RecentUnconfirmed = new UnconfirmedSignups(2, TestClock.NowUtc.AddMinutes(-5)) };
        var result = await new RegisterAccountCommandHandler(identity, db, new FakeActivityLogger(), BlankUserDirectory.Instance,
            UnlimitedThrottle.Instance, TestClock.New(), Signups.CappedAt(3), NullLogger<RegisterAccountCommandHandler>.Instance, TestNetworkKeys.Instance, TestEmailKeys.Instance)
            .Handle(new RegisterAccountCommand("new@academy.test", "Passw0rd!", "Sara", null, null, Base, true), default);

        Assert.True(result.Succeeded);
        Assert.Null(result.PausedForSeconds);
    }

    private static RegisterAccountCommand SignUp(string email, string network)
        => new(email, "Passw0rd!", "Sara", null, null, Base, true) { ClientNetwork = network };

    [Fact]
    public async Task Register_PerNetworkCap_PausesOneNetworkAfterFiveSignUps_ForNewAndTakenEmailsAlike()
    {
        var clock = new FakeTimeProvider(TestClock.Start);
        var throttle = NewThrottle(clock);
        var identity = new FakeIdentity();
        identity.Users["taken@academy.test"] = (new IdentityUserSummary("u1", "taken@academy.test", "T", "T"), true);
        var handler = new RegisterAccountCommandHandler(identity, NewDb(), new FakeActivityLogger(), BlankUserDirectory.Instance,
            throttle, clock, Signups.NetworkCappedAt(5), NullLogger<RegisterAccountCommandHandler>.Instance, TestNetworkKeys.Instance, TestEmailKeys.Instance);

        for (var i = 0; i < 5; i++)
        {
            clock.Advance(TimeSpan.FromMinutes(1));
            Assert.True((await handler.Handle(SignUp($"new{i}@academy.test", "203.0.113.7"), default)).Succeeded);
        }

        var newEmail = await handler.Handle(SignUp("sixth@academy.test", "203.0.113.7"), default);
        var takenEmail = await handler.Handle(SignUp("taken@academy.test", "203.0.113.7"), default);

        // The same paused answer for both, until the network's first seat frees (taken 4 minutes ago).
        Assert.False(newEmail.Succeeded);
        Assert.Equal(56 * 60, newEmail.PausedForSeconds);
        Assert.Equal(newEmail.PausedForSeconds, takenEmail.PausedForSeconds);
        Assert.False(takenEmail.Succeeded);
        Assert.False(identity.Users.ContainsKey("sixth@academy.test"));

        // Another network is not affected, and the first one gets a seat back after the hour.
        Assert.True((await handler.Handle(SignUp("other@academy.test", "198.51.100.4"), default)).Succeeded);
        clock.Advance(TimeSpan.FromMinutes(56));
        Assert.True((await handler.Handle(SignUp("later@academy.test", "203.0.113.7"), default)).Succeeded);
    }

    [Fact]
    public async Task Register_PerNetworkCap_DefaultsToTwentySignUps_SoASchoolLabBehindOneAddressCanSignUpAClass()
    {
        var clock = new FakeTimeProvider(TestClock.Start);
        var handler = new RegisterAccountCommandHandler(new FakeIdentity(), NewDb(), new FakeActivityLogger(), BlankUserDirectory.Instance,
            NewThrottle(clock), clock, Signups.Open, NullLogger<RegisterAccountCommandHandler>.Instance, TestNetworkKeys.Instance, TestEmailKeys.Instance);

        Assert.Equal(20, new Madarik.Application.Common.Options.RegistrationOptions().MaxSignupsPerIpPerHour);
        for (var i = 0; i < 20; i++)
            Assert.True((await handler.Handle(SignUp($"pupil{i}@academy.test", "203.0.113.7"), default)).Succeeded);
        Assert.NotNull((await handler.Handle(SignUp("pupil20@academy.test", "203.0.113.7"), default)).PausedForSeconds);
    }

    private sealed class RecordingThrottle : IRequestThrottle
    {
        public List<string> Keys { get; } = [];

        public Task<ThrottleResult> TryAcquireAsync(string key, TimeSpan window, CancellationToken ct = default)
        {
            Keys.Add(key);
            return Task.FromResult(new ThrottleResult(true, TimeSpan.Zero));
        }

        public Task ReleaseAsync(string key, CancellationToken ct = default) => Task.CompletedTask;

        public Task<bool> IsHeldAsync(string key, CancellationToken ct = default) => Task.FromResult(false);
    }

    [Fact]
    public async Task Register_NetworkSeatKey_HoldsAKeyedHash_NeitherTheAddressNorItsPlainSha256()
    {
        const string network = "203.0.113.7";
        var throttle = new RecordingThrottle();
        var handler = new RegisterAccountCommandHandler(new FakeIdentity(), NewDb(), new FakeActivityLogger(), BlankUserDirectory.Instance,
            throttle, TestClock.New(), Signups.Open, NullLogger<RegisterAccountCommandHandler>.Instance, TestNetworkKeys.Instance, TestEmailKeys.Instance);

        await handler.Handle(SignUp("new@academy.test", network), default);

        var seat = Assert.Single(throttle.Keys, k => k.StartsWith("signup-network:", StringComparison.Ordinal));
        var plainSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(network)));
        Assert.Equal($"signup-network:{TestNetworkKeys.Instance.Hash(network)}:0", seat);
        Assert.DoesNotContain(plainSha256, seat, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(network, seat, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Register_ASiteWidePause_DoesNotUseUpTheNetworksSeats()
    {
        var clock = new FakeTimeProvider(TestClock.Start);
        var identity = new FakeIdentity { RecentUnconfirmed = new UnconfirmedSignups(3, TestClock.NowUtc.AddMinutes(-20)) };
        var handler = new RegisterAccountCommandHandler(identity, NewDb(), new FakeActivityLogger(), BlankUserDirectory.Instance,
            NewThrottle(clock), clock, Signups.CappedAt(3), NullLogger<RegisterAccountCommandHandler>.Instance, TestNetworkKeys.Instance, TestEmailKeys.Instance);

        for (var i = 0; i < 10; i++)
            Assert.NotNull((await handler.Handle(SignUp("new@academy.test", "203.0.113.7"), default)).PausedForSeconds);

        identity.RecentUnconfirmed = new UnconfirmedSignups(0, null);
        Assert.True((await handler.Handle(SignUp("new@academy.test", "203.0.113.7"), default)).Succeeded);
    }

    [Fact]
    public async Task Register_SiteWidePause_LogsAWarning()
    {
        var logger = new RecordingLogger<RegisterAccountCommandHandler>();
        var identity = new FakeIdentity { RecentUnconfirmed = new UnconfirmedSignups(3, TestClock.NowUtc.AddMinutes(-20)) };
        var handler = new RegisterAccountCommandHandler(identity, NewDb(), new FakeActivityLogger(), BlankUserDirectory.Instance,
            UnlimitedThrottle.Instance, TestClock.New(), Signups.CappedAt(3), logger, TestNetworkKeys.Instance, TestEmailKeys.Instance);

        await handler.Handle(SignUp("new@academy.test", "203.0.113.7"), default);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(Microsoft.Extensions.Logging.LogLevel.Warning, entry.Level);
        Assert.DoesNotContain("203.0.113.7", entry.Message, StringComparison.Ordinal);
    }


    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Register_ExistingEmail_LooksLikeSuccess_AndEmailsTheOwner(bool ownerConfirmed)
    {
        var db = NewDb();
        var identity = new FakeIdentity();
        var owner = new IdentityUserSummary("owner-1", "taken@academy.test", "Owner", "المالك");
        identity.Users[owner.Email] = (owner, ownerConfirmed);
        var logger = new FakeActivityLogger();

        var result = await new RegisterAccountCommandHandler(identity, db, logger, BlankUserDirectory.Instance, UnlimitedThrottle.Instance, TestClock.New(), Signups.Open, NullLogger<RegisterAccountCommandHandler>.Instance, TestNetworkKeys.Instance, TestEmailKeys.Instance).Handle(
            new RegisterAccountCommand("taken@academy.test", "Passw0rd!", "Someone", null, null, Base, true), default);

        Assert.True(result.Succeeded);
        Assert.Empty(result.Errors);
        Assert.Single(identity.Users); // no second account
        var mail = Assert.Single(await db.OutboxMessages.ToListAsync());
        Assert.Contains(ownerConfirmed ? "forgot-password" : "confirm-email", mail.ContentJson);
        Assert.Contains("Account.RegisterExistingEmail", logger.Actions);
    }

    /// <summary>
    /// The existing-account path answered with the stored spelling ("Taken@...") while a new account echoed the typed one,
    /// so typing an address in another case told anyone it was registered. Both now answer with what was typed.
    /// </summary>
    [Fact]
    public async Task RegisteringAnExistingEmailInAnotherCase_AnswersWithTheTypedSpelling()
    {
        var identity = new FakeIdentity();
        var owner = new IdentityUserSummary("owner-1", "Taken@Academy.test", "Owner", "المالك");
        identity.Users[owner.Email] = (owner, true);

        var result = await new RegisterAccountCommandHandler(identity, NewDb(), new FakeActivityLogger(), BlankUserDirectory.Instance, UnlimitedThrottle.Instance, TestClock.New(), Signups.Open, NullLogger<RegisterAccountCommandHandler>.Instance, TestNetworkKeys.Instance, TestEmailKeys.Instance).Handle(
            new RegisterAccountCommand(" taken@academy.test ", "Passw0rd!", "Someone", null, null, Base, true), default);

        Assert.True(result.Succeeded);
        Assert.Equal("taken@academy.test", result.Email);
    }

    /// <summary>
    /// The sign-up form's submit-once guard now loads after first paint, so a fast double click can post twice. The
    /// server makes the second post harmless: one account, the same "check your inbox" answer, and the second post only
    /// mails the owner. (A truly concurrent pair is caught by the unique user-name index: UserName is the email, and a
    /// failed create re-reads the account, as Register_IdentityFailure shows for the error path.)
    /// </summary>
    [Fact]
    public async Task Register_SubmittedTwice_CreatesOneAccount_AndBothAnswersLookTheSame()
    {
        var db = NewDb();
        var identity = new FakeIdentity();
        var handler = new RegisterAccountCommandHandler(identity, db, new FakeActivityLogger(), BlankUserDirectory.Instance, UnlimitedThrottle.Instance, TestClock.New(), Signups.Open, NullLogger<RegisterAccountCommandHandler>.Instance, TestNetworkKeys.Instance, TestEmailKeys.Instance);
        var command = new RegisterAccountCommand("twice@academy.test", "Passw0rd!", "Sara", null, null, Base, true);

        var first = await handler.Handle(command, default);
        var second = await handler.Handle(command, default);

        Assert.True(first.Succeeded);
        Assert.True(second.Succeeded);
        Assert.Equal(first.Errors, second.Errors);
        Assert.Single(identity.Users);
    }

    [Fact]
    public async Task Register_WeakPassword_FailsTheSameWay_ForNewAndExistingEmails()
    {
        var identity = new FakeIdentity { PasswordErrors = ["Too short."] };
        identity.Users["taken@academy.test"] = (new IdentityUserSummary("o", "taken@academy.test", "O", "O"), true);

        var forExisting = await new RegisterAccountCommandHandler(identity, NewDb(), new FakeActivityLogger(), BlankUserDirectory.Instance, UnlimitedThrottle.Instance, TestClock.New(), Signups.Open, NullLogger<RegisterAccountCommandHandler>.Instance, TestNetworkKeys.Instance, TestEmailKeys.Instance).Handle(
            new RegisterAccountCommand("taken@academy.test", "x", "A", null, null, Base, true), default);
        var forNew = await new RegisterAccountCommandHandler(identity, NewDb(), new FakeActivityLogger(), BlankUserDirectory.Instance, UnlimitedThrottle.Instance, TestClock.New(), Signups.Open, NullLogger<RegisterAccountCommandHandler>.Instance, TestNetworkKeys.Instance, TestEmailKeys.Instance).Handle(
            new RegisterAccountCommand("fresh@academy.test", "x", "A", null, null, Base, true), default);

        Assert.False(forExisting.Succeeded);
        Assert.Equal(forNew.Errors, forExisting.Errors);
    }

    [Fact]
    public async Task Register_IdentityFailure_ReturnsErrors_AndWritesNothing()
    {
        var db = NewDb();
        var identity = new FakeIdentity { CreateErrors = ["Email 'x' is already taken."] };
        var handler = new RegisterAccountCommandHandler(identity, db, new FakeActivityLogger(), BlankUserDirectory.Instance, UnlimitedThrottle.Instance, TestClock.New(), Signups.Open, NullLogger<RegisterAccountCommandHandler>.Instance, TestNetworkKeys.Instance, TestEmailKeys.Instance);

        var result = await handler.Handle(new RegisterAccountCommand("x@academy.test", "Passw0rd!", "X", "س", null, Base, true), default);

        Assert.False(result.Succeeded);
        Assert.Single(result.Errors);
        Assert.Empty(db.OutboxMessages);
        Assert.Empty(db.InstructorApplications);
    }

    [Fact]
    public async Task Register_ExistingEmail_SpendsTheSamePasswordHashCost_AsANewAccount()
    {
        var identity = new FakeIdentity();
        identity.Users["taken@academy.test"] = (new IdentityUserSummary("o", "taken@academy.test", "O", "O"), true);

        await new RegisterAccountCommandHandler(identity, NewDb(), new FakeActivityLogger(), BlankUserDirectory.Instance, UnlimitedThrottle.Instance, TestClock.New(), Signups.Open, NullLogger<RegisterAccountCommandHandler>.Instance, TestNetworkKeys.Instance, TestEmailKeys.Instance).Handle(
            new RegisterAccountCommand("taken@academy.test", "Passw0rd!", "A", null, null, Base, true), default);

        Assert.Equal(1, identity.HashCostCalls);
    }

    /// <summary>
    /// Pre-hijack: someone signs up first with a victim's address and their own password. When the victim then signs up,
    /// the unconfirmed account takes the victim's password and names (the squatter's password stops working), and the
    /// confirmation link goes to the victim, who also has to type that password to confirm.
    /// </summary>
    [Fact]
    public async Task Register_OverAnUnconfirmedAccount_ReplacesTheSquattersPassword_AndSendsTheLinkAgain()
    {
        var db = NewDb();
        var identity = new FakeIdentity();
        var handler = new RegisterAccountCommandHandler(identity, db, new FakeActivityLogger(), BlankUserDirectory.Instance, UnlimitedThrottle.Instance, TestClock.New(), Signups.Open, NullLogger<RegisterAccountCommandHandler>.Instance, TestNetworkKeys.Instance, TestEmailKeys.Instance);

        await handler.Handle(new RegisterAccountCommand("victim@academy.test", "Squatter-1!", "Squatter", null, null, Base, true), default);
        var userId = identity.Users["victim@academy.test"].User.UserId;
        var victim = await handler.Handle(new RegisterAccountCommand("victim@academy.test", "Victim-Pass-2!", "Victim", "الضحية", null, Base, true), default);

        Assert.True(victim.Succeeded);
        Assert.Equal(1, identity.ReplacedSignups);
        Assert.Equal("Victim-Pass-2!", identity.Passwords[userId]);
        Assert.Equal("Victim", identity.Users["victim@academy.test"].User.FullNameEn);
        Assert.Equal(2, await db.OutboxMessages.CountAsync());   // one confirmation link for each sign-up
        Assert.Equal(ConfirmEmailOutcome.WrongPassword, (await identity.ConfirmEmailAsync(userId, "CONFIRM-CODE", "Squatter-1!")).Outcome);
        Assert.Equal(ConfirmEmailOutcome.Confirmed, (await identity.ConfirmEmailAsync(userId, "CONFIRM-CODE", "Victim-Pass-2!")).Outcome);
    }

    /// <summary>
    /// A repeated sign-up that applies to teach hands its application to the takeover (saved with it), instead of the
    /// "application sent" screen promising one that was never made.
    /// </summary>
    [Fact]
    public async Task Register_AsAnInstructorOverAnUnconfirmedAccount_SavesTheNewRegistrantsApplicationWithTheTakeover()
    {
        var identity = new FakeIdentity();
        var handler = new RegisterAccountCommandHandler(identity, NewDb(), new FakeActivityLogger(), BlankUserDirectory.Instance, UnlimitedThrottle.Instance, TestClock.New(), Signups.Open, NullLogger<RegisterAccountCommandHandler>.Instance, TestNetworkKeys.Instance, TestEmailKeys.Instance);
        await handler.Handle(new RegisterAccountCommand("victim@academy.test", "Squatter-1!", "Squatter", null, null, Base, true), default);
        var userId = identity.Users["victim@academy.test"].User.UserId;

        var result = await handler.Handle(new RegisterAccountCommand("victim@academy.test", "Victim-Pass-2!", "Victim", "الضحية",
            new TeachingApplicationInput("Data engineer", null, "Ten years of SQL.", null), Base, true), default);

        Assert.True(result.AppliedToTeach);
        var application = identity.ReplacementApplications[userId];
        Assert.Equal((userId, "Victim", "الضحية", "Data engineer", "Data engineer", InstructorApplicationStatus.Pending),
            (application.ApplicantUserId, application.FullNameEn, application.FullNameAr, application.TitleEn, application.TitleAr, application.Status));
    }

    /// <summary>SEC-16: a refused takeover drops the new application with everything else, so the page must not report one.</summary>
    [Fact]
    public async Task ARefusedRepeatInstructorSignUp_DoesNotReportAnApplication()
    {
        var identity = new FakeIdentity();
        var handler = new RegisterAccountCommandHandler(identity, NewDb(), new FakeActivityLogger(), BlankUserDirectory.Instance, UnlimitedThrottle.Instance, TestClock.New(), Signups.Open, NullLogger<RegisterAccountCommandHandler>.Instance, TestNetworkKeys.Instance, TestEmailKeys.Instance);
        await handler.Handle(new RegisterAccountCommand("victim@academy.test", "Squatter-1!", "Squatter", null, null, Base, true), default);
        identity.RefuseReplacement = true;

        var result = await handler.Handle(new RegisterAccountCommand("victim@academy.test", "Victim-Pass-2!", "Victim", "الضحية",
            new TeachingApplicationInput("Data engineer", null, "Ten years of SQL.", null), Base, true), default);

        Assert.True(result.Succeeded);
        Assert.False(result.AppliedToTeach);
        Assert.Empty(identity.ReplacementApplications);
    }

    [Fact]
    public async Task Register_OverAConfirmedAccount_ChangesNothing_AndOnlyNotifiesTheOwner()
    {
        var db = NewDb();
        var identity = new FakeIdentity();
        identity.Users["owner@academy.test"] = (new IdentityUserSummary("o", "owner@academy.test", "Owner", "المالك"), true);
        identity.Passwords["o"] = "Owner-Pass-1!";

        var result = await new RegisterAccountCommandHandler(identity, db, new FakeActivityLogger(), BlankUserDirectory.Instance, UnlimitedThrottle.Instance, TestClock.New(), Signups.Open, NullLogger<RegisterAccountCommandHandler>.Instance, TestNetworkKeys.Instance, TestEmailKeys.Instance)
            .Handle(new RegisterAccountCommand("owner@academy.test", "Other-Pass-2!", "Other", null, null, Base, true), default);

        Assert.True(result.Succeeded);   // the same screen as a new sign-up
        Assert.Equal(0, identity.ReplacedSignups);
        Assert.Equal("Owner-Pass-1!", identity.Passwords["o"]);
        Assert.Single(db.OutboxMessages);   // the "someone tried to sign up with your address" notice
    }

    private static DistributedRequestThrottle NewThrottle(TimeProvider clock)
        => new(new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())), clock, NullLogger<DistributedRequestThrottle>.Instance);

    [Fact]
    public async Task AccountEmails_AreLimitedPerRecipient_NotJustPerIp()
    {
        var db = NewDb();
        var clock = new FakeTimeProvider(TestClock.Start);
        var throttle = NewThrottle(clock);
        var identity = new FakeIdentity();
        await identity.CreateStudentAsync("victim@academy.test", "p", "V", "ف", TestClock.NowUtc);
        identity.Users["victim@academy.test"] = (identity.Users["victim@academy.test"].User, true);

        // Someone repeats "sign up with this email" and "forgot password" for the same victim.
        var register = new RegisterAccountCommandHandler(identity, db, new FakeActivityLogger(), BlankUserDirectory.Instance, throttle, clock, Signups.Open, NullLogger<RegisterAccountCommandHandler>.Instance, TestNetworkKeys.Instance, TestEmailKeys.Instance);
        var reset = new RequestPasswordResetCommandHandler(identity, db, throttle, TestEmailKeys.Instance);
        for (var i = 0; i < 5; i++)
        {
            var r = await register.Handle(new RegisterAccountCommand("victim@academy.test", "Passw0rd!", "X", null, null, Base, true), default);
            Assert.True(r.Succeeded); // same screen every time
            await reset.Handle(new RequestPasswordResetCommand("Victim@Academy.test ", Base), default);
        }

        Assert.Equal(2, await db.OutboxMessages.CountAsync()); // one notice + one reset link

        clock.Advance(TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(1)); // AccountLinks.RecipientWindow
        Assert.True(await reset.Handle(new RequestPasswordResetCommand("victim@academy.test", Base), default));
        Assert.Equal(3, await db.OutboxMessages.CountAsync());
    }

    [Fact]
    public async Task ConfirmationResend_IsLimitedPerRecipient()
    {
        var db = NewDb();
        var identity = new FakeIdentity();
        await identity.CreateStudentAsync("u@academy.test", "p", "U", "ي", TestClock.NowUtc);
        var handler = new ResendEmailConfirmationCommandHandler(identity, db, NewThrottle(TestClock.New()), TestEmailKeys.Instance);

        Assert.True(await handler.Handle(new ResendEmailConfirmationCommand("u@academy.test", Base), default));
        Assert.False(await handler.Handle(new ResendEmailConfirmationCommand("u@academy.test", Base), default));
        Assert.Single(db.OutboxMessages);
    }

    [Theory]
    [InlineData("not-an-email", "https://a.test")]
    [InlineData("a@b.test", "javascript:alert(1)")]
    [InlineData("a@b.test", "/relative")]
    public void RegisterValidator_RejectsBadEmailOrLinkBase(string email, string linkBase)
    {
        var validation = new RegisterAccountCommandValidator().Validate(
            new RegisterAccountCommand(email, "Passw0rd!", "Name", null, null, linkBase, true));
        Assert.False(validation.IsValid);
    }

    // ═══════════ Coupons and the clock ═══════════

    private static async Task<(AppDbContext Db, Course Course)> SeedCourseAsync(decimal price = 200m)
    {
        var db = NewDb();
        var category = new Category("Eng", "هندسة", "eng");
        var instructor = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", "/a.jpg", "inst");
        await db.Categories.AddAsync(category);
        await db.InstructorProfiles.AddAsync(instructor);
        var course = new Course("Course", "دورة", "course", "Valid description.", "وصف صالح للدورة.",
            price, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, true, 0, 60, CourseStatus.Published);
        await db.Courses.AddAsync(course);
        await db.SaveChangesAsync();
        return (db, course);
    }

    [Fact]
    public async Task CheckoutPreview_UsesInjectedClock_ForCouponExpiry()
    {
        var (db, course) = await SeedCourseAsync();
        var expiry = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        await db.Coupons.AddAsync(new CouponCode("save25", 25, expiry));
        await db.SaveChangesAsync();

        var before = new GetCheckoutPreviewQueryHandler(db, new FakeTimeProvider(new DateTimeOffset(expiry.AddDays(-1))), TestUser.Student("s"));
        var valid = await before.Handle(new GetCheckoutPreviewQuery(course.Id, " Save25 ", "s@academy.test"), default);
        Assert.True(valid.IsCouponValid);
        Assert.Equal(150m, valid.FinalPrice);
        Assert.Equal("SAVE25", valid.AppliedCouponCode);

        var after = new GetCheckoutPreviewQueryHandler(db, new FakeTimeProvider(new DateTimeOffset(expiry.AddDays(1))), TestUser.Student("s"));
        var expired = await after.Handle(new GetCheckoutPreviewQuery(course.Id, "SAVE25", "s@academy.test"), default);
        Assert.False(expired.IsCouponValid);
        Assert.Equal(200m, expired.FinalPrice);
    }

    [Fact]
    public async Task CheckoutPreview_AssignedCoupon_RejectsOtherEmails()
    {
        var (db, course) = await SeedCourseAsync();
        await db.Coupons.AddAsync(new CouponCode("VIP", 100, TestClock.NowUtc.AddDays(5), assignedEmail: "vip@academy.test"));
        await db.SaveChangesAsync();
        var handler = new GetCheckoutPreviewQueryHandler(db, TestClock.New(), TestUser.Student("s"));

        Assert.False((await handler.Handle(new GetCheckoutPreviewQuery(course.Id, "VIP", "other@academy.test"), default)).IsCouponValid);
        var mine = await handler.Handle(new GetCheckoutPreviewQuery(course.Id, "VIP", "VIP@academy.test"), default);
        Assert.True(mine.IsCouponValid);
        Assert.Equal(0m, mine.FinalPrice);
    }

    [Fact]
    public void CreateCouponValidator_ComparesExpiryAgainstInjectedClock()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var signer = new CouponCodeSigner(new EphemeralDataProtectionProvider(), clock);
        var admin = TestUser.Admin();
        var validator = new CreateCouponCommandValidator(clock, signer, admin);

        Assert.False(validator.Validate(new CreateCouponCommand("OLD", signer.Sign("OLD", admin.UserId!), 10, 5, new DateTime(2029, 12, 31, 0, 0, 0, DateTimeKind.Utc))).IsValid);
        Assert.True(validator.Validate(new CreateCouponCommand("NEW", signer.Sign("NEW", admin.UserId!), 10, 5, new DateTime(2030, 2, 1, 0, 0, 0, DateTimeKind.Utc))).IsValid);
    }

    [Fact]
    public void MarkDeleted_FlagsEntity_ForInterceptorToStamp()
    {
        var coupon = new CouponCode("GONE", 10, TestClock.NowUtc.AddDays(1));
        coupon.MarkDeleted();
        Assert.True(coupon.IsDeleted);
        Assert.False(coupon.CanBeRedeemedBy(null, TestClock.NowUtc));
    }
}
