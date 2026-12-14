using System.Globalization;
using Microsoft.AspNetCore.Identity;

namespace Madarik.Infrastructure.Identity;

/// <summary>
/// The authenticator (TOTP) key of an account, kept encrypted in AspNetUserTokens by <see cref="ProtectedUserStore"/>.
/// A key exists only while two-factor authentication is on, or while its setup is pending (created after the current
/// password was checked, shown once, confirmed with a code within <see cref="PendingLifetime"/>).
/// UserManager.ResetAuthenticatorKeyAsync is not used: it rotates the security stamp, which signs the user out everywhere.
/// </summary>
public static class AuthenticatorKeys
{
    /// <summary>The token row Identity's user store uses for the key (UserStoreBase).</summary>
    public const string LoginProvider = "[AspNetUserStore]";
    public const string Name = "AuthenticatorKey";

    /// <summary>When the pending key was created (UTC ticks), in a token row next to the key.</summary>
    public const string PendingSinceName = "AuthenticatorKeyPendingSince";

    /// <summary>A key shown on an unattended screen stops being usable for the setup after this long.</summary>
    public static readonly TimeSpan PendingLifetime = TimeSpan.FromMinutes(15);

    /// <summary>A new key for a pending setup. Replaces any earlier pending key; the security stamp is unchanged.</summary>
    public static async Task<string> CreatePendingAsync(UserManager<ApplicationUser> users, ApplicationUser user, DateTimeOffset nowUtc)
    {
        var key = users.GenerateNewAuthenticatorKey();
        IdentityResults.Check(await users.SetAuthenticationTokenAsync(user, LoginProvider, Name, key));
        IdentityResults.Check(await users.SetAuthenticationTokenAsync(user, LoginProvider, PendingSinceName,
            nowUtc.UtcTicks.ToString(CultureInfo.InvariantCulture)));
        return key;
    }

    /// <summary>
    /// Two-factor is off and a key created by the setup step less than <see cref="PendingLifetime"/> ago exists.
    /// A key without a creation time (from before the limit) is treated as expired.
    /// </summary>
    public static async Task<bool> HasPendingAsync(UserManager<ApplicationUser> users, ApplicationUser user, DateTimeOffset nowUtc)
    {
        if (user.TwoFactorEnabled || string.IsNullOrWhiteSpace(await users.GetAuthenticatorKeyAsync(user)))
            return false;

        var since = await users.GetAuthenticationTokenAsync(user, LoginProvider, PendingSinceName);
        return long.TryParse(since, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks) &&
               ticks <= DateTimeOffset.MaxValue.UtcTicks &&
               nowUtc - new DateTimeOffset(ticks, TimeSpan.Zero) <= PendingLifetime;
    }

    /// <summary>A key (active or pending) or its setup time is still stored.</summary>
    public static async Task<bool> ExistsAsync(UserManager<ApplicationUser> users, ApplicationUser user)
        => !string.IsNullOrEmpty(await users.GetAuthenticatorKeyAsync(user)) ||
           await users.GetAuthenticationTokenAsync(user, LoginProvider, PendingSinceName) is not null;

    /// <summary>
    /// Two-factor turned off: no key stays behind for a later "enable" to reuse. The setup time goes first: if removing
    /// the key itself is then refused, the key left behind has no setup time and is never a pending setup.
    /// </summary>
    public static async Task RemoveAsync(UserManager<ApplicationUser> users, ApplicationUser user)
    {
        IdentityResults.Check(await users.RemoveAuthenticationTokenAsync(user, LoginProvider, PendingSinceName));
        IdentityResults.Check(await users.RemoveAuthenticationTokenAsync(user, LoginProvider, Name));
    }
}
