using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.Infrastructure;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// SEC-07: whoever signs up first with someone else's address can also apply to teach. When the mailbox's owner takes the
/// account over (a reset link that activates it, or a repeated sign-up), the squatter's pending application goes with the
/// squatter's name and password, in the same save: approving it would have published the squatter's name, title and bio
/// as the owner's instructor profile, and it blocked the owner's own application.
/// </summary>
public sealed class ATakeoverDropsTheSquattersTeachingApplicationTests
{
    private const string SquatterPassword = "Squatter-Pass-2026!";
    private const string OwnerPassword = "Owner-Pass-2026!";

    [Fact]
    public async Task AnActivatingReset_DropsTheSquattersTeachingApplication()
    {
        var (database, host) = await SquattedAccountWithApplicationAsync();
        var identity = host.Registration(database.Clock);
        var code = (await identity.CreatePasswordResetCodeAsync(host.User.Id))!;

        var result = await identity.ResetPasswordAsync(host.User.Id, code, OwnerPassword,
            new AccountOwnerDetails("Real Owner", "Real Owner", TestClock.NowUtc));

        Assert.True(result.Succeeded);
        await AssertWithdrawnAsync(database);
    }

    [Fact]
    public async Task ARefusedActivatingReset_KeepsTheApplication()
    {
        var (database, host) = await SquattedAccountWithApplicationAsync();
        var identity = host.Registration(database.Clock);
        var owner = new AccountOwnerDetails("Real Owner", "Real Owner", TestClock.NowUtc);

        Assert.False((await identity.ResetPasswordAsync(host.User.Id, "made-up", OwnerPassword, owner)).Succeeded);
        var code = (await identity.CreatePasswordResetCodeAsync(host.User.Id))!;
        Assert.False((await identity.ResetPasswordAsync(host.User.Id, code, "short", owner)).Succeeded);
        // A later save through the same context must not carry a removal left behind by the refused attempt.
        Assert.True((await host.Users.UpdateAsync(host.User)).Succeeded);

        await using var check = database.NewContext();
        var application = await check.InstructorApplications.SingleAsync();
        Assert.Equal(InstructorApplicationStatus.Pending, application.Status);
    }

    [Fact]
    public async Task ARepeatedSignUp_DropsTheSquattersTeachingApplication()
    {
        var (database, host) = await SquattedAccountWithApplicationAsync();
        var identity = host.Registration(database.Clock);

        Assert.True(await identity.ReplaceUnconfirmedSignupAsync(host.User.Id, OwnerPassword, "Real Owner", "Real Owner", TestClock.NowUtc));

        await AssertWithdrawnAsync(database);
    }

    /// <summary>
    /// Owner decision: a repeated sign-up as an instructor withdraws the earlier registrant's application and saves its
    /// own in the same save as the takeover, so the "application sent" screen is true.
    /// </summary>
    [Fact]
    public async Task ARepeatedInstructorSignUp_LeavesExactlyOnePendingApplicationOfTheNewRegistrant()
    {
        var (database, host) = await SquattedAccountWithApplicationAsync();
        var identity = host.Registration(database.Clock);
        var own = new InstructorApplication(host.User.Id, "Real Owner", "المالك", "Data engineer", "مهندس بيانات", "Ten years of SQL.", "عشر سنوات.");

        Assert.True(await identity.ReplaceUnconfirmedSignupAsync(host.User.Id, OwnerPassword, "Real Owner", "المالك", TestClock.NowUtc, own));

        await using var check = database.NewContext();
        var pending = Assert.Single(await check.InstructorApplications.Where(a => a.Status == InstructorApplicationStatus.Pending).ToListAsync());
        Assert.Equal((host.User.Id, "Real Owner", "Data engineer"), (pending.ApplicantUserId, pending.FullNameEn, pending.TitleEn));
        Assert.Single(await check.InstructorApplications.IgnoreQueryFilters().Where(a => a.IsDeleted).ToListAsync());
    }

    /// <summary>
    /// SEC-17: the withdrawn application stayed under the owner's account with the squatter's name, title and bio. The
    /// takeover erases them in the same save, whichever way the owner takes the account over.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASquattersWithdrawnApplication_HoldsNoPersonalDataAfterTheTakeover(bool byReset)
    {
        var (database, host) = await SquattedAccountWithApplicationAsync();
        var identity = host.Registration(database.Clock);
        if (byReset)
        {
            var code = (await identity.CreatePasswordResetCodeAsync(host.User.Id))!;
            Assert.True((await identity.ResetPasswordAsync(host.User.Id, code, OwnerPassword,
                new AccountOwnerDetails("Real Owner", "Real Owner", TestClock.NowUtc))).Succeeded);
        }
        else
        {
            Assert.True(await identity.ReplaceUnconfirmedSignupAsync(host.User.Id, OwnerPassword, "Real Owner", "Real Owner", TestClock.NowUtc));
        }

        await using var check = database.NewContext();
        var withdrawn = await check.InstructorApplications.IgnoreQueryFilters().SingleAsync();
        Assert.True(withdrawn.IsDeleted);
        Assert.Equal(host.User.Id, withdrawn.ApplicantUserId);
        string[] squatters = ["Squatter", "دخيل", "Fake title", "لقب", "Fake bio.", "سيرة."];
        Assert.DoesNotContain(withdrawn.FullNameEn, squatters);
        Assert.DoesNotContain(withdrawn.FullNameAr, squatters);
        Assert.Equal(("", "", "", ""), (withdrawn.TitleEn, withdrawn.TitleAr, withdrawn.BioEn, withdrawn.BioAr));
    }

    /// <summary>
    /// SEC-11: when the takeover's save was refused, the tracked account kept the new password, names and stamp while the
    /// applications went back: the handler's next save (the audit row and the mail) then stored the takeover with the
    /// squatter's application still in place. A refused takeover now leaves nothing for that save.
    /// </summary>
    [Fact]
    public async Task RefusedRepeatSignup_SavesNeitherPasswordNorKeepsApplication()
    {
        var (database, host) = await SquattedAccountWithApplicationAsync();
        var identity = host.Registration(database.Clock);
        var own = new InstructorApplication(host.User.Id, "Real Owner", "المالك", "Data engineer", "مهندس بيانات", "Ten years of SQL.", "عشر سنوات.");
        host.Refusals.RefuseAfter(0);

        Assert.False(await identity.ReplaceUnconfirmedSignupAsync(host.User.Id, OwnerPassword, "Real Owner", "المالك", TestClock.NowUtc, own));
        host.Refusals.Stop();
        // The handler's own save that follows (NotifyExistingOwnerAsync) runs on the same context.
        await host.Services.GetRequiredService<AppDbContext>().SaveChangesAsync();

        var stored = await host.StoredAsync();
        Assert.True(await host.Users.CheckPasswordAsync(stored, SquatterPassword));
        Assert.False(await host.Users.CheckPasswordAsync(stored, OwnerPassword));
        Assert.NotEqual("Real Owner", stored.FullNameEn);
        await using var check = database.NewContext();
        var application = await check.InstructorApplications.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(("Fake title", InstructorApplicationStatus.Pending, false), (application.TitleEn, application.Status, application.IsDeleted));
    }

    [Fact]
    public async Task AnActivatedAccountsReset_KeepsItsOwnApplication()
    {
        var (database, host) = await SquattedAccountWithApplicationAsync();
        host.User.EmailConfirmed = true;
        Assert.True((await host.Users.UpdateAsync(host.User)).Succeeded);
        var identity = host.Registration(database.Clock);
        var code = (await identity.CreatePasswordResetCodeAsync(host.User.Id))!;

        Assert.True((await identity.ResetPasswordAsync(host.User.Id, code, OwnerPassword)).Succeeded);

        await using var check = database.NewContext();
        Assert.Equal(InstructorApplicationStatus.Pending, (await check.InstructorApplications.SingleAsync()).Status);
    }

    private static async Task<(SqliteTestDatabase Database, IdentityTestHost Host)> SquattedAccountWithApplicationAsync()
    {
        var database = await SqliteTestDatabase.CreateAsync();
        var host = await IdentityTestHost.CreateAsync(SquatterPassword, emailConfirmed: false, signedIn: false, clock: database.Clock, sqlite: database);
        await using var db = database.NewContext();
        db.InstructorApplications.Add(new InstructorApplication(host.User.Id, "Squatter", "دخيل", "Fake title", "لقب", "Fake bio.", "سيرة."));
        await db.SaveChangesAsync();
        return (database, host);
    }

    /// <summary>Soft-deleted through the interceptor (stamped, never hard-deleted), so no admin sees or approves it.</summary>
    private static async Task AssertWithdrawnAsync(SqliteTestDatabase database)
    {
        await using var check = database.NewContext();
        Assert.Empty(await check.InstructorApplications.ToListAsync());
        var stored = await check.InstructorApplications.IgnoreQueryFilters().SingleAsync();
        Assert.True(stored.IsDeleted);
        Assert.NotNull(stored.DeletedAtUtc);
    }
}
