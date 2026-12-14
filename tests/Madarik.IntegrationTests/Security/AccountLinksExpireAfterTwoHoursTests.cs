using Madarik.Infrastructure.Identity;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// Reset and confirmation links lived Identity's default of 1 day, so a leaked inbox or a forwarded mail stayed useful
/// all day. The site's own Identity setup now limits them to 2 hours. Identity's token provider reads the system clock
/// (not the injected TimeProvider), so the test back-dates the creation time written inside a real token instead.
/// </summary>
public sealed class AccountLinksExpireAfterTwoHoursTests(TestSite site) : IClassFixture<TestSite>
{
    [Fact]
    public async Task APasswordResetLink_OlderThanTwoHours_IsRefused()
    {
        using var scope = site.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        // The protector Identity's token provider uses (its options name).
        var tokens = scope.ServiceProvider.GetRequiredService<IDataProtectionProvider>()
            .CreateProtector(scope.ServiceProvider.GetRequiredService<IOptions<DataProtectionTokenProviderOptions>>().Value.Name);
        var email = $"reset-{Guid.NewGuid():N}@academy.test";
        var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true };
        Assert.True((await users.CreateAsync(user, "Quiet-Harbor-4821!")).Succeeded);

        var token = await users.GeneratePasswordResetTokenAsync(user);

        Assert.True((await users.ResetPasswordAsync(user, BackDated(tokens, token, TimeSpan.FromMinutes(118)), "Second-Harbor-4822!")).Succeeded);
        var later = await users.GeneratePasswordResetTokenAsync(user);
        var refused = await users.ResetPasswordAsync(user, BackDated(tokens, later, TimeSpan.FromMinutes(121)), "Third-Harbor-4823!");
        Assert.Contains(refused.Errors, e => e.Code == nameof(IdentityErrorDescriber.InvalidToken));
    }

    // Email-change and email-confirmation tokens come from the same Default provider (TokenOptions.DefaultProvider) and lifetime.
    [Fact]
    public async Task AnEmailChangeLink_OlderThanTwoHours_IsRefused()
    {
        using var scope = site.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var tokens = scope.ServiceProvider.GetRequiredService<IDataProtectionProvider>()
            .CreateProtector(scope.ServiceProvider.GetRequiredService<IOptions<DataProtectionTokenProviderOptions>>().Value.Name);
        var email = $"change-{Guid.NewGuid():N}@academy.test";
        var user = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true };
        Assert.True((await users.CreateAsync(user, "Quiet-Harbor-4821!")).Succeeded);

        var first = $"first-{Guid.NewGuid():N}@academy.test";
        var token = await users.GenerateChangeEmailTokenAsync(user, first);
        Assert.True((await users.ChangeEmailAsync(user, first, BackDated(tokens, token, TimeSpan.FromMinutes(118)))).Succeeded);
        var second = $"second-{Guid.NewGuid():N}@academy.test";
        var later = await users.GenerateChangeEmailTokenAsync(user, second);
        var refused = await users.ChangeEmailAsync(user, second, BackDated(tokens, later, TimeSpan.FromMinutes(121)));
        Assert.Contains(refused.Errors, e => e.Code == nameof(IdentityErrorDescriber.InvalidToken));
    }

    // DataProtectorTokenProvider in ASP.NET Core Identity 10.0 writes [creation UTC ticks (Int64)][user id][purpose]
    // [security stamp] before protecting it. The first check fails clearly if a later Identity changes that layout.
    private static string BackDated(IDataProtector tokens, string token, TimeSpan age)
    {
        var payload = tokens.Unprotect(Convert.FromBase64String(token));
        var created = BitConverter.ToInt64(payload, 0);
        var now = TimeProvider.System.GetUtcNow().UtcTicks;
        Assert.True(Math.Abs(now - created) < TimeSpan.FromMinutes(5).Ticks,
            $"The token no longer starts with its creation ticks (read {created}, now {now}); update BackDated for the current Identity layout.");
        BitConverter.GetBytes(created - age.Ticks).CopyTo(payload, 0);
        return Convert.ToBase64String(tokens.Protect(payload));
    }
}
