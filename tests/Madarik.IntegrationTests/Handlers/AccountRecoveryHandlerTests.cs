// Email confirmation and password reset handlers: a wrong or unknown code fails the same way and is never audited.
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Account;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

public sealed class AccountRecoveryHandlerTests
{
    private const string Base = "https://academy.test";

    private static AppDbContext NewDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"Recovery_{Guid.NewGuid():N}").Options);

    [Fact]
    public async Task ConfirmEmail_WrongCode_IsAnInvalidLink_RightCodeAndPassword_ConfirmsAndLogs()
    {
        var identity = new FakeIdentityRegistration();
        await identity.CreateStudentAsync("c@academy.test", "p", "C", "ج", TestClock.NowUtc);
        var userId = identity.Users["c@academy.test"].User.UserId;
        var logger = new RecordingAudit();
        var handler = new ConfirmEmailCommandHandler(identity, logger);

        Assert.Equal(ConfirmEmailOutcome.InvalidLink, await handler.Handle(new ConfirmEmailCommand(userId, "WRONG", "p"), default));
        Assert.Empty(logger.Actions);
        Assert.Equal(ConfirmEmailOutcome.Confirmed, await handler.Handle(new ConfirmEmailCommand(userId, "CONFIRM-CODE", "p"), default));
        Assert.Contains("Account.EmailConfirmed", logger.Actions);
    }

    /// <summary>
    /// The link alone no longer confirms: someone who registered a victim's address first could otherwise have the
    /// victim's click confirm an account whose password only the squatter knows (pre-hijack).
    /// </summary>
    [Fact]
    public async Task ConfirmEmail_RightLinkWithAnotherPassword_IsRefused_AndNothingIsConfirmed()
    {
        var identity = new FakeIdentityRegistration();
        await identity.CreateStudentAsync("victim@academy.test", "squatter-password", "V", "ف", TestClock.NowUtc);
        var userId = identity.Users["victim@academy.test"].User.UserId;
        var logger = new RecordingAudit();

        var outcome = await new ConfirmEmailCommandHandler(identity, logger)
            .Handle(new ConfirmEmailCommand(userId, "CONFIRM-CODE", "victim-password"), default);

        Assert.Equal(ConfirmEmailOutcome.WrongPassword, outcome);
        Assert.False(identity.Users["victim@academy.test"].Confirmed);
        Assert.Empty(logger.Actions);
    }

    [Fact]
    public async Task ConfirmEmail_SecondClick_StillSucceeds_ButIsNotAuditedAgain()
    {
        var identity = new FakeIdentityRegistration();
        await identity.CreateStudentAsync("twice@academy.test", "p", "T", "ت", TestClock.NowUtc);
        var userId = identity.Users["twice@academy.test"].User.UserId;
        var logger = new RecordingAudit();
        var handler = new ConfirmEmailCommandHandler(identity, logger);

        Assert.Equal(ConfirmEmailOutcome.Confirmed, await handler.Handle(new ConfirmEmailCommand(userId, "CONFIRM-CODE", "p"), default));
        Assert.Equal(ConfirmEmailOutcome.Confirmed, await handler.Handle(new ConfirmEmailCommand(userId, "CONFIRM-CODE", "p"), default));

        Assert.Single(logger.Actions, a => a == "Account.EmailConfirmed");
    }

    [Fact]
    public async Task ResendConfirmation_OnlyForUnconfirmedAccounts()
    {
        var db = NewDb();
        var identity = new FakeIdentityRegistration();
        await identity.CreateStudentAsync("u@academy.test", "p", "U", "ي", TestClock.NowUtc);
        var handler = new ResendEmailConfirmationCommandHandler(identity, db, UnlimitedThrottle.Instance, TestEmailKeys.Instance);

        Assert.False(await handler.Handle(new ResendEmailConfirmationCommand("ghost@academy.test", Base), default));
        Assert.True(await handler.Handle(new ResendEmailConfirmationCommand("u@academy.test", Base), default));
        Assert.Single(db.OutboxMessages);

        identity.Users["u@academy.test"] = (identity.Users["u@academy.test"].User, true);
        Assert.False(await handler.Handle(new ResendEmailConfirmationCommand("u@academy.test", Base), default));
        Assert.Single(db.OutboxMessages);
    }

    /// <summary>
    /// F17: the "reset" seat of a registered address was stored under a plain SHA-256 of it, so whoever could read the
    /// shared store could test a guessed address. The key is the site's keyed hash, never a digest anyone can recompute.
    /// </summary>
    [Fact]
    public async Task ForgotPassword_KeysTheMailSeat_WithTheKeyedHash_NotAPlainDigest()
    {
        var identity = new FakeIdentityRegistration();
        await identity.CreateStudentAsync("p@academy.test", "p", "P", "ب", TestClock.NowUtc);
        identity.Users["p@academy.test"] = (identity.Users["p@academy.test"].User, true);
        var store = new KeyRecordingCache();
        var throttle = new Madarik.Infrastructure.Caching.DistributedRequestThrottle(store, TestClock.New(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<Madarik.Infrastructure.Caching.DistributedRequestThrottle>.Instance);

        Assert.True(await new RequestPasswordResetCommandHandler(identity, NewDb(), throttle, TestEmailKeys.Instance)
            .Handle(new RequestPasswordResetCommand("p@academy.test", Base), default));

        var key = Assert.Single(store.Keys, k => k.Contains("account-mail:reset:", StringComparison.Ordinal));
        Assert.EndsWith(TestEmailKeys.Instance.Hash("p@academy.test"), key, StringComparison.Ordinal);
        foreach (var spelling in new[] { "p@academy.test", "P@ACADEMY.TEST" })
            Assert.DoesNotContain(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(spelling))),
                key, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A sign-up that was never activated gets the reset link too: activation asks for the password chosen at sign-up, so
    /// a real owner who forgot it had no way in. Opening the link proves the mailbox, and the new password activates it.
    /// </summary>
    [Fact]
    public async Task ForgotPassword_AlsoSendsTheLink_ToAnAccountNeverActivated()
    {
        var db = NewDb();
        var identity = new FakeIdentityRegistration();
        await identity.CreateStudentAsync("p@academy.test", "p", "P", "ب", TestClock.NowUtc);
        var handler = new RequestPasswordResetCommandHandler(identity, db, UnlimitedThrottle.Instance, TestEmailKeys.Instance);

        Assert.True(await handler.Handle(new RequestPasswordResetCommand("p@academy.test", Base), default));
        var mail = Assert.Single(db.OutboxMessages);
        Assert.Contains($"{Base}/account/reset-password?email=p%40academy.test", mail.ContentJson);
        Assert.Contains("code=RESET-CODE", mail.ContentJson);
    }

    [Fact]
    public async Task SettingANewPasswordFromTheLink_ActivatesAnAccountNeverActivated()
    {
        var host = await IdentityTestHost.CreateAsync("Old-Pass-2026!", emailConfirmed: false, signedIn: false);
        var identity = host.Registration();

        Assert.False((await identity.ResetPasswordAsync(host.User.Id, "made-up", "New-Pass-2026!")).Succeeded);
        Assert.False((await host.StoredAsync()).EmailConfirmed);   // a refused link activates nothing

        var code = (await identity.CreatePasswordResetCodeAsync(host.User.Id))!;
        var owner = new AccountOwnerDetails("Owner", "Owner", TestClock.NowUtc);
        Assert.True((await identity.ResetPasswordAsync(host.User.Id, code, "New-Pass-2026!", owner)).Succeeded);
        Assert.True((await host.StoredAsync()).EmailConfirmed);
    }

    [Fact]
    public async Task AResetOnAnActivatedAccount_KeepsItsNames()
    {
        var host = await IdentityTestHost.CreateAsync("Old-Pass-2026!", emailConfirmed: true, signedIn: false);
        host.User.FullNameEn = "Owner";
        host.User.TermsAcceptedAtUtc = TestClock.NowUtc;
        Assert.True((await host.Users.UpdateAsync(host.User)).Succeeded);
        var identity = host.Registration();

        var code = (await identity.CreatePasswordResetCodeAsync(host.User.Id))!;
        // Details sent for an activated account (only a forged post can) change nothing.
        Assert.True((await identity.ResetPasswordAsync(host.User.Id, code, "New-Pass-2026!",
            new AccountOwnerDetails("Someone Else", "Someone Else", TestClock.NowUtc.AddDays(1)))).Succeeded);

        var stored = await host.StoredAsync();
        Assert.Equal("Owner", stored.FullNameEn);
        Assert.Equal(TestClock.NowUtc, stored.TermsAcceptedAtUtc);
    }

    /// <summary>An Arabic reset email opens the Arabic page: the link carries the mail's language.</summary>
    [Fact]
    public async Task AnArabicResetLink_OpensTheArabicPage()
    {
        var previous = System.Globalization.CultureInfo.CurrentUICulture;
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("ar");
        try
        {
            var db = NewDb();
            var identity = new FakeIdentityRegistration();
            await identity.CreateStudentAsync("p@academy.test", "p", "P", "ب", TestClock.NowUtc);
            identity.Users["p@academy.test"] = (identity.Users["p@academy.test"].User, true);

            Assert.True(await new RequestPasswordResetCommandHandler(identity, db, UnlimitedThrottle.Instance, TestEmailKeys.Instance)
                .Handle(new RequestPasswordResetCommand("p@academy.test", Base), default));

            Assert.Contains("culture=ar", Assert.Single(db.OutboxMessages).ContentJson);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public async Task ResetPassword_UnknownEmail_IsAnsweredLikeAnInvalidLink()
    {
        // A fake success for an unknown address while a registered one answers "invalid link" to a guessed code told
        // the two apart. Both now get the invalid-link answer, and nothing is logged.
        var identity = new FakeIdentityRegistration();
        var logger = new RecordingAudit();
        var sessions = new RecordingSessionCutoffs();
        var handler = new ResetPasswordCommandHandler(identity, logger, sessions, new NoLiveSessions(), TestClock.New(), SignInAttemptsFor.New(TimeProvider.System), UnlimitedThrottle.Instance);

        var result = await handler.Handle(new ResetPasswordCommand("ghost@academy.test", "RESET-CODE", "N3wPass!"), default);

        Assert.False(result.Succeeded);
        Assert.Equal(["Invalid token."], result.Errors);
        Assert.Empty(logger.Actions);
        Assert.Empty(sessions.Ended);
    }

    [Fact]
    public async Task ResetPassword_BadCode_ReturnsErrors_GoodCode_LogsAndEndsEverySession()
    {
        var identity = new FakeIdentityRegistration();
        await identity.CreateStudentAsync("r@academy.test", "p", "R", "ر", TestClock.NowUtc);
        identity.Users["r@academy.test"] = (identity.Users["r@academy.test"].User, true);
        var userId = identity.Users["r@academy.test"].User.UserId;
        var logger = new RecordingAudit();
        var sessions = new RecordingSessionCutoffs();
        var live = new NoLiveSessions();
        var handler = new ResetPasswordCommandHandler(identity, logger, sessions, live, TestClock.New(), SignInAttemptsFor.New(TimeProvider.System), UnlimitedThrottle.Instance);

        var bad = await handler.Handle(new ResetPasswordCommand("r@academy.test", "BAD", "N3wPass!"), default);
        Assert.False(bad.Succeeded);
        Assert.Empty(logger.Actions);
        Assert.Empty(sessions.Ended);

        var good = await handler.Handle(new ResetPasswordCommand("r@academy.test", "RESET-CODE", "N3wPass!"), default);
        Assert.True(good.Succeeded);
        Assert.Contains("Account.PasswordReset", logger.Actions);
        // What the old password let in ends with it: every session, at the moment of the reset, and every open connection.
        Assert.Equal([(userId, TestClock.Start, SessionEndReason.SignedOutEverywhere)], sessions.Ended);
        Assert.Equal([userId], live.Ended);
    }
}
