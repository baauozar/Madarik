using Madarik.Domain.Constants;
using Madarik.Infrastructure.Identity;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// Approving an applicant rotated their security stamp, which signed the new instructor out on every device within two
/// minutes. A grant only adds rights: the stamp stays, and the 2-minute stamp check brings the role into the cookie.
/// A removal still rotates it, so other devices lose the role.
/// </summary>
public sealed class RoleGrantsKeepTheSessionTests
{
    private static async Task<(IdentityTestHost Host, IdentityRoleService Roles)> ArrangeAsync()
    {
        var host = await IdentityTestHost.CreateAsync("Correct-Horse-91!");
        var roleManager = host.Services.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var role in new[] { AppRoles.Instructor, AppRoles.Admin })
            Assert.True((await roleManager.CreateAsync(new IdentityRole(role))).Succeeded);
        return (host, new IdentityRoleService(host.Users, TestClock.New()));
    }

    [Fact]
    public async Task PromotingToInstructor_GrantsTheRole_AndKeepsTheStamp()
    {
        var (host, roles) = await ArrangeAsync();
        var stamp = await host.Users.GetSecurityStampAsync(host.User);

        await roles.PromoteToInstructorAsync(host.User.Id);

        var user = (await host.Users.FindByIdAsync(host.User.Id))!;
        Assert.True(await host.Users.IsInRoleAsync(user, AppRoles.Instructor));
        Assert.Equal(stamp, await host.Users.GetSecurityStampAsync(user));
    }

    [Fact]
    public async Task GrantingARole_KeepsTheStamp_RemovingItRotatesIt()
    {
        var (host, roles) = await ArrangeAsync();
        var stamp = await host.Users.GetSecurityStampAsync(host.User);

        Assert.NotNull(await roles.AddToRoleAsync(host.User.Id, AppRoles.Admin));
        Assert.Equal(stamp, await host.Users.GetSecurityStampAsync((await host.Users.FindByIdAsync(host.User.Id))!));

        Assert.NotNull(await roles.RemoveFromRoleAsync(host.User.Id, AppRoles.Admin));
        Assert.NotEqual(stamp, await host.Users.GetSecurityStampAsync((await host.Users.FindByIdAsync(host.User.Id))!));
    }
}
