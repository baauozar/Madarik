using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Admin;
using Madarik.Domain.Constants;
using Madarik.Domain.Exceptions;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// What one admin may do to another: no lock and no 2FA reset of another admin until the Admin role is
/// removed, never your own 2FA reset or Admin role, and never the last admin's role. Ids are compared after the account
/// is resolved: Identity finds "ADMIN-1" for "admin-1", and the typed id let an admin remove their own role.
/// </summary>
public sealed class AdminOnAdminRulesTests
{
    private const string Me = "admin-1";
    private const string OtherAdmin = "admin-2";
    private const string Student = "student-1";

    private static TestUser SignedInAdmin() => new(Me, AppRoles.Admin) { Email = "me@test", DisplayName = "Me" };

    /// <summary>Accounts and roles as Identity keeps them: ids are found whatever their letter case.</summary>
    private sealed class Directory : IIdentityAccountAdminService, IIdentityRoleService
    {
        public Dictionary<string, HashSet<string>> Roles { get; } = new(StringComparer.OrdinalIgnoreCase)
        {
            [Me] = [AppRoles.Admin],
            [OtherAdmin] = [AppRoles.Admin],
            [Student] = [AppRoles.Student]
        };

        public List<string> Changes { get; } = [];

        /// <summary>Accounts locked out now (sign-in failures or an earlier lock).</summary>
        public HashSet<string> Locked { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Runs right after a role is removed: another admin's request finishing at the same moment.</summary>
        public Action? AfterRemove { get; set; }

        private string? Resolve(string userId) => Roles.Keys.FirstOrDefault(k => string.Equals(k, userId, StringComparison.OrdinalIgnoreCase));

        private static IdentityUserSummary Summary(string id) => new(id, id + "@test", id, id);

        public Task<IdentityUserSummary?> FindAsync(string userId, CancellationToken ct = default)
            => Task.FromResult(Resolve(userId) is { } id ? Summary(id) : null);

        public Task<bool> IsInRoleAsync(string userId, string role, CancellationToken ct = default)
            => Task.FromResult(Resolve(userId) is { } id && Roles[id].Contains(role));

        public Task<IdentityUserSummary?> ResetTwoFactorAsync(string userId, CancellationToken ct = default)
        {
            Changes.Add("reset:" + userId);
            return Task.FromResult<IdentityUserSummary?>(Summary(Resolve(userId)!));
        }

        public Task<IdentityUserSummary?> SetLockoutAsync(string userId, DateTimeOffset? lockoutEndUtc, CancellationToken ct = default)
        {
            Changes.Add((lockoutEndUtc is null ? "unlock:" : "lock:") + userId);
            return Task.FromResult<IdentityUserSummary?>(Summary(Resolve(userId)!));
        }

        public Task<IdentityUserSummary?> RemoveFromRoleAsync(string userId, string role, CancellationToken ct = default)
        {
            if (Resolve(userId) is not { } id || !Roles[id].Remove(role))
                return Task.FromResult<IdentityUserSummary?>(null);
            Changes.Add($"remove:{role}:{id}");
            AfterRemove?.Invoke();
            return Task.FromResult<IdentityUserSummary?>(Summary(id));
        }

        public Task<IdentityUserSummary?> AddToRoleAsync(string userId, string role, CancellationToken ct = default)
        {
            if (Resolve(userId) is not { } id || !Roles[id].Add(role))
                return Task.FromResult<IdentityUserSummary?>(null);
            Changes.Add($"add:{role}:{id}");
            return Task.FromResult<IdentityUserSummary?>(Summary(id));
        }

        public Task<int> CountUnlockedInRoleAsync(string role, string? exceptUserId = null, CancellationToken ct = default)
            => Task.FromResult(Roles.Count(r => r.Value.Contains(role) && !Locked.Contains(r.Key) &&
                                                !string.Equals(r.Key, exceptUserId, StringComparison.Ordinal)));

        public Task PromoteToInstructorAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> IsEmailConfirmedAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<AdminUsersPageDto> ListUsersAsync(string? search, int page, int pageSize, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> IsLockedOutAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IdentityUserSummary?> ConfirmEmailAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> DeleteAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> AnonymizeAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class NoAudit : IActivityLogger
    {
        public Task LogAsync(string action, string targetEntity, string targetId, string details, CancellationToken ct = default, string? actorUserId = null, string? actorEmail = null) => Task.CompletedTask;
        public Task StageAsync(string action, string targetEntity, string targetId, string details, CancellationToken ct = default, string? actorUserId = null, string? actorEmail = null) => Task.CompletedTask;
    }

    private static RemoveUserRoleCommandHandler RemoveRole(Directory directory)
    {
        var clock = TestClock.New();
        return new(SignedInAdmin(), directory, directory, TestSessions.Tracker(clock), new NoLiveSessions(), new NoAudit(), clock, NewDb());
    }

    private static AppDbContext NewDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"AdminOnAdmin_{Guid.NewGuid():N}").Options);

    private static ResetUserTwoFactorCommandHandler ResetTwoFactor(Directory directory)
    {
        var clock = TestClock.New();
        return new(directory, SignedInAdmin(), TestSessions.Tracker(clock), new NoLiveSessions(), new NoAudit(), clock);
    }

    private static SetUserLockoutCommandHandler Lockout(Directory directory)
    {
        var clock = TestClock.New();
        return new(directory, SignedInAdmin(), TestSessions.Tracker(clock), new NoLiveSessions(), new NoAudit(), clock, SignInAttemptsFor.New(clock), NewDb());
    }

    [Theory]
    [InlineData(Me)]
    [InlineData("ADMIN-1")]
    [InlineData("Admin-1")]
    public async Task Admin_CannotRemoveOwnAdminRole_WhateverTheIdCasing(string typedId)
    {
        var directory = new Directory();

        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            RemoveRole(directory).Handle(new RemoveUserRoleCommand(typedId, AppRoles.Admin), default).AsTask());

        Assert.Empty(directory.Changes);
        Assert.Contains(AppRoles.Admin, directory.Roles[Me]);
    }

    [Theory]
    [InlineData(Me)]
    [InlineData("ADMIN-1")]
    public async Task Admin_CannotResetOwnTwoFactor(string typedId)
    {
        var directory = new Directory();

        var result = await ResetTwoFactor(directory).Handle(new ResetUserTwoFactorCommand(typedId), default);

        Assert.Equal(UserAccountOutcome.ProtectedAccount, result.Outcome);
        Assert.Empty(directory.Changes);
    }

    [Theory]
    [InlineData(OtherAdmin)]
    [InlineData("ADMIN-2")]
    public async Task Admin_CannotLockOrResetAnotherAdmin(string typedId)
    {
        var directory = new Directory();

        var lockResult = await Lockout(directory).Handle(new SetUserLockoutCommand(typedId, Lock: true), default);
        var resetResult = await ResetTwoFactor(directory).Handle(new ResetUserTwoFactorCommand(typedId), default);

        Assert.Equal(UserAccountOutcome.AdminAccount, lockResult.Outcome);
        Assert.Equal(UserAccountOutcome.AdminAccount, resetResult.Outcome);
        Assert.Empty(directory.Changes);

        // Once the Admin role is removed, both work.
        directory.Roles[OtherAdmin].Remove(AppRoles.Admin);
        Assert.Equal(UserAccountOutcome.Done, (await Lockout(directory).Handle(new SetUserLockoutCommand(typedId, Lock: true), default)).Outcome);
        Assert.Equal(UserAccountOutcome.Done, (await ResetTwoFactor(directory).Handle(new ResetUserTwoFactorCommand(typedId), default)).Outcome);
    }

    [Fact]
    public async Task AnotherAdmin_LockedOutBySignInFailures_CanStillBeUnlocked()
    {
        var directory = new Directory();

        var result = await Lockout(directory).Handle(new SetUserLockoutCommand(OtherAdmin, Lock: false), default);

        Assert.Equal(UserAccountOutcome.Done, result.Outcome);
        Assert.Equal(["unlock:" + OtherAdmin], directory.Changes);
    }

    [Theory]
    [InlineData(Me)]
    [InlineData("ADMIN-1")]
    public async Task Admin_CannotLockOwnAccount_WhateverTheIdCasing(string typedId)
    {
        var directory = new Directory();

        var result = await Lockout(directory).Handle(new SetUserLockoutCommand(typedId, Lock: true), default);

        Assert.Equal(UserAccountOutcome.ProtectedAccount, result.Outcome);
        Assert.Empty(directory.Changes);
    }

    [Fact]
    public async Task LastAdmin_CannotBeDemoted()
    {
        // The signed-in admin lost the role a moment ago (another admin's request); the account left is the last admin.
        var directory = new Directory();
        directory.Roles[Me].Remove(AppRoles.Admin);

        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            RemoveRole(directory).Handle(new RemoveUserRoleCommand(OtherAdmin, AppRoles.Admin), default).AsTask());

        Assert.Empty(directory.Changes);
        Assert.Contains(AppRoles.Admin, directory.Roles[OtherAdmin]);
    }

    [Fact]
    public async Task TwoAdminsDemotingEachOther_AtTheSameMoment_LeaveOneAdmin()
    {
        // Both checks saw two admins; the other request removes my role right after mine removes theirs.
        var directory = new Directory();
        directory.AfterRemove = () => { directory.AfterRemove = null; directory.Roles[Me].Remove(AppRoles.Admin); };

        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            RemoveRole(directory).Handle(new RemoveUserRoleCommand(OtherAdmin, AppRoles.Admin), default).AsTask());

        Assert.Equal(1, await directory.CountUnlockedInRoleAsync(AppRoles.Admin));
        Assert.Contains(AppRoles.Admin, directory.Roles[OtherAdmin]);   // put back
    }

    [Fact]
    public async Task TheLastUnlockedAdmin_CannotBeDemoted_WhileTheOtherAdminsAreLocked()
    {
        // I lost the role a moment ago; of the two admins left, one is locked out and cannot sign in to fix anything.
        var directory = new Directory();
        directory.Roles[Me].Remove(AppRoles.Admin);
        directory.Roles["admin-3"] = [AppRoles.Admin];
        directory.Locked.Add("admin-3");

        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            RemoveRole(directory).Handle(new RemoveUserRoleCommand(OtherAdmin, AppRoles.Admin), default).AsTask());

        Assert.Empty(directory.Changes);
    }

    [Fact]
    public async Task ALockedAdmin_CanBeDemoted_WhileAnUnlockedAdminRemains()
    {
        var directory = new Directory();
        directory.Locked.Add(OtherAdmin);

        var email = await RemoveRole(directory).Handle(new RemoveUserRoleCommand(OtherAdmin, AppRoles.Admin), default);

        Assert.Equal(OtherAdmin + "@test", email);
        Assert.Equal(["remove:" + AppRoles.Admin + ":" + OtherAdmin], directory.Changes);
    }

    [Fact]
    public async Task AnotherAdmin_CanBeDemoted_WhileAnAdminRemains()
    {
        var directory = new Directory();

        var email = await RemoveRole(directory).Handle(new RemoveUserRoleCommand("ADMIN-2", AppRoles.Admin), default);

        Assert.Equal(OtherAdmin + "@test", email);
        Assert.DoesNotContain(AppRoles.Admin, directory.Roles[OtherAdmin]);
    }

    // ─── the real role service ───

    private sealed class SwitchableUserValidator : IUserValidator<ApplicationUser>
    {
        public bool Refuse { get; set; }

        public Task<IdentityResult> ValidateAsync(UserManager<ApplicationUser> manager, ApplicationUser user)
            => Task.FromResult(Refuse ? IdentityResult.Failed(new IdentityError { Code = "Refused", Description = "Refused." }) : IdentityResult.Success);
    }

    [Fact]
    public async Task RoleService_CountsOnlyUnlockedAdmins_AndReportsARefusedRoleChange()
    {
        var validator = new SwitchableUserValidator();
        var services = new ServiceCollection().AddLogging();
        var database = $"Roles_{Guid.NewGuid():N}";
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(database));
        services.AddIdentity<ApplicationUser, IdentityRole>().AddEntityFrameworkStores<AppDbContext>();
        services.AddSingleton<IUserValidator<ApplicationUser>>(validator);
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        await roleManager.CreateAsync(new IdentityRole(AppRoles.Admin));
        await roleManager.CreateAsync(new IdentityRole(AppRoles.Student));
        var clock = TestClock.New();

        async Task<ApplicationUser> AdminAsync(string email, DateTimeOffset? lockoutEnd)
        {
            var user = new ApplicationUser { UserName = email, Email = email, LockoutEnd = lockoutEnd };
            Assert.True((await users.CreateAsync(user)).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, AppRoles.Admin)).Succeeded);
            return user;
        }

        var active = await AdminAsync("active@test.local", lockoutEnd: null);
        var lockedOut = await AdminAsync("locked@test.local", clock.GetUtcNow().AddMinutes(10));
        await AdminAsync("lock-over@test.local", clock.GetUtcNow().AddMinutes(-1));
        var roles = new IdentityRoleService(users, clock);

        Assert.Equal(2, await roles.CountUnlockedInRoleAsync(AppRoles.Admin));
        Assert.Equal(1, await roles.CountUnlockedInRoleAsync(AppRoles.Admin, exceptUserId: active.Id));

        // The same rule on the app's clock where Approve reads it (SEC-14): a lock that ended no longer counts.
        var accounts = new IdentityAccountAdminService(users, null!, clock, new TwoFactorStatusCache(clock));
        Assert.True(await accounts.IsLockedOutAsync(lockedOut.Id));
        Assert.False(await accounts.IsLockedOutAsync(active.Id));
        Assert.False(await accounts.IsLockedOutAsync((await users.FindByEmailAsync("lock-over@test.local"))!.Id));
        Assert.False(await accounts.IsLockedOutAsync("no-such-user"));

        // Identity refuses (validation, concurrency): the caller is told, so a last-admin rollback can never fail silently.
        validator.Refuse = true;
        await Assert.ThrowsAsync<IdentityChangeRefusedException>(() => roles.AddToRoleAsync(lockedOut.Id, AppRoles.Student));
        await Assert.ThrowsAsync<IdentityChangeRefusedException>(() => roles.RemoveFromRoleAsync(active.Id, AppRoles.Admin));
    }
}
