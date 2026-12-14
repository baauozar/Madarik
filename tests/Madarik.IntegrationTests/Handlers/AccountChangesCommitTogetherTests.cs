using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Account;
using Madarik.Application.Features.Admin;
using Madarik.Domain.Constants;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.Infrastructure;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>
/// Identity saves on the same context as the handler, but each step used to commit on its own: a refusal or failure
/// half-way left an email changed under "not changed", or a granted role with no instructor profile and no audit row.
/// Each change now runs in one transaction (SQLite here, so the transaction is real).
/// </summary>
public sealed class AccountChangesCommitTogetherTests
{
    private const string Password = "Current-Pass-2026!";
    private const string Base = "https://x.test";

    private sealed class Directory(string userId, string email) : IUserDirectory
    {
        public Task<string?> GetEmailAsync(string id, CancellationToken ct = default) => Task.FromResult<string?>(id == userId ? email : null);
        public Task<IReadOnlyList<string>> GetEmailsInRoleAsync(string role, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<(string? FullNameEn, string? FullNameAr)> GetDisplayNamesAsync(string id, CancellationToken ct = default) => Task.FromResult<(string?, string?)>((null, null));
    }

    private sealed class FailingAudit : IActivityLogger
    {
        public Task LogAsync(string action, string targetEntity, string targetId, string details, CancellationToken ct = default, string? actorUserId = null, string? actorEmail = null)
            => throw new InvalidOperationException("audit store down");
        public Task StageAsync(string action, string targetEntity, string targetId, string details, CancellationToken ct = default, string? actorUserId = null, string? actorEmail = null)
            => throw new InvalidOperationException("audit store down");
    }

    [Fact]
    public async Task ARefusedSignInNameAfterTheEmail_LeavesTheOldEmail()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var host = await IdentityTestHost.CreateAsync(Password, sqlite: database);
        var identity = host.Registration();
        var code = (await identity.CreateEmailChangeCodeAsync(host.User.Id, "new@test.local"))!;
        var db = host.Services.GetRequiredService<AppDbContext>();

        host.Refusals.RefuseAfter(1);   // the email is saved, the sign-in name is refused
        var changed = await new ConfirmEmailChangeCommandHandler(identity, new Directory(host.User.Id, "learner@test.local"), db, new RecordingAudit(), RecordingProxy<IIdentityAccountAdminService>.Create())
            .Handle(new ConfirmEmailChangeCommand(host.User.Id, "new@test.local", code, Base), default);

        Assert.False(changed);
        await using var check = database.NewContext();
        var stored = await check.Users.AsNoTracking().SingleAsync(u => u.Id == host.User.Id);
        Assert.Equal(("learner@test.local", "learner@test.local"), (stored.Email, stored.UserName));
        Assert.Empty(await check.OutboxMessages.AsNoTracking().ToListAsync());
    }

    [Fact]
    public async Task WithoutTheTransaction_ThatRefusalWouldComeAfterTheEmailWasSaved()
    {
        // The scenario above is real: called alone, Identity saves the email and then refuses the sign-in name.
        await using var database = await SqliteTestDatabase.CreateAsync();
        var host = await IdentityTestHost.CreateAsync(Password, sqlite: database);
        var identity = host.Registration();
        var code = (await identity.CreateEmailChangeCodeAsync(host.User.Id, "new@test.local"))!;

        host.Refusals.RefuseAfter(1);
        Assert.False((await identity.ChangeEmailAsync(host.User.Id, "new@test.local", code)).Succeeded);

        await using var check = database.NewContext();
        var stored = await check.Users.AsNoTracking().SingleAsync(u => u.Id == host.User.Id);
        Assert.Equal(("new@test.local", "learner@test.local"), (stored.Email, stored.UserName));
    }

    [Fact]
    public async Task AnEmailChange_SavesEverythingTogether()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var host = await IdentityTestHost.CreateAsync(Password, sqlite: database);
        var identity = host.Registration();
        var code = (await identity.CreateEmailChangeCodeAsync(host.User.Id, "new@test.local"))!;

        Assert.True(await new ConfirmEmailChangeCommandHandler(identity, new Directory(host.User.Id, "learner@test.local"),
                host.Services.GetRequiredService<AppDbContext>(), new RecordingAudit(), RecordingProxy<IIdentityAccountAdminService>.Create())
            .Handle(new ConfirmEmailChangeCommand(host.User.Id, "new@test.local", code, Base), default));

        await using var check = database.NewContext();
        var stored = await check.Users.AsNoTracking().SingleAsync(u => u.Id == host.User.Id);
        Assert.Equal(("new@test.local", "new@test.local"), (stored.Email, stored.UserName));
        Assert.Single(await check.OutboxMessages.AsNoTracking().ToListAsync());
    }

    [Fact]
    public async Task AFailedSaveAfterGrantingTheInstructorRole_TakesTheRoleBack()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var host = await IdentityTestHost.CreateAsync(Password, sqlite: database);
        var roles = host.Services.GetRequiredService<Microsoft.AspNetCore.Identity.RoleManager<Microsoft.AspNetCore.Identity.IdentityRole>>();
        await roles.CreateAsync(new Microsoft.AspNetCore.Identity.IdentityRole(AppRoles.Instructor));
        var db = host.Services.GetRequiredService<AppDbContext>();

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await new AssignUserRoleCommandHandler(db, new IdentityRoleService(host.Users, TestClock.New()), new FailingAudit())
                .Handle(new AssignUserRoleCommand(host.User.Id, AppRoles.Instructor), default));

        await using var check = database.NewContext();
        Assert.Empty(await check.UserRoles.AsNoTracking().Where(r => r.UserId == host.User.Id).ToListAsync());
        Assert.Empty(await check.InstructorProfiles.IgnoreQueryFilters().AsNoTracking().ToListAsync());
    }
}
