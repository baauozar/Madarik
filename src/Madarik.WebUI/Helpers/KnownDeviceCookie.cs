using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Madarik.Infrastructure.Identity;
using Microsoft.AspNetCore.DataProtection;

namespace Madarik.WebUI.Helpers;

/// <summary>
/// "This browser has signed in to this account before" (OWASP device cookies). Anyone can send wrong passwords for an
/// address and pause its sign-in counter; a browser that holds this cookie for the account is counted on a counter of its
/// own instead (<see cref="Madarik.Application.Common.Security.SignInAttemptKeys.KnownDevice"/>), so the owner still
/// signs in while a stranger keeps the address paused. A completed sign-in or a password reset (which proves the mailbox)
/// writes it.
/// <para>
/// One cookie holds an entry per account (<see cref="MaxAccounts"/> at most, so a shared computer keeps each student's
/// apart). Each entry carries the account id, a random device id, when it was issued, and a fingerprint of the account's
/// password hash, so a new password (changed or reset) voids every older entry. It is not tied to the security stamp:
/// signing out rotates the stamp, and an owner who signed out would lose the cookie just when it is needed. Encrypted and
/// signed with Data Protection under its own purpose; an entry older than <see cref="Lifetime"/> is ignored. A browser
/// whose own counter pauses has its entry dropped. A copied cookie is still limited by its own counter (5 attempts per
/// 15 minutes), so it gives no more guesses than the address does.
/// </para>
/// Written only in the response to a successful sign-in or reset, which already sets cookies: public pages stay cacheable.
/// </summary>
public sealed class KnownDeviceCookie(bool liveDeployment, IDataProtectionProvider dataProtection, TimeProvider clock)
{
    public const string HostOnlyName = "__Host-Madarik.Device";
    public const string DevelopmentName = "Madarik.Device";
    public const string Purpose = "Madarik.KnownDevice.v1";
    public const int MaxAccounts = 5;
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(180);

    private readonly IDataProtector _protector = dataProtection.CreateProtector(Purpose);

    public string Name { get; } = liveDeployment ? HostOnlyName : DevelopmentName;

    private sealed record Entry(string U, string D, string P, long I);

    /// <summary>The device id this browser holds for the account, or null when it holds none that is still valid.</summary>
    public string? DeviceFor(HttpContext http, ApplicationUser user)
    {
        var now = clock.GetUtcNow().UtcTicks;
        var entry = Read(http).FirstOrDefault(e => string.Equals(e.U, user.Id, StringComparison.Ordinal));
        return entry is not null && entry.I + Lifetime.Ticks > now &&
               CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(entry.P), Encoding.ASCII.GetBytes(Fingerprint(user)))
            ? entry.D
            : null;
    }

    /// <summary>Writes (or renews) this browser's entry for the account, keeping its device id when it already has one.</summary>
    public void Remember(HttpContext http, ApplicationUser user)
    {
        var now = clock.GetUtcNow();
        var entries = Read(http).Where(e => e.I + Lifetime.Ticks > now.UtcTicks).ToList();
        var deviceId = entries.FirstOrDefault(e => string.Equals(e.U, user.Id, StringComparison.Ordinal))?.D
                       ?? Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        entries.RemoveAll(e => string.Equals(e.U, user.Id, StringComparison.Ordinal));
        entries.Add(new Entry(user.Id, deviceId, Fingerprint(user), now.UtcTicks));
        Write(http, entries.OrderByDescending(e => e.I).Take(MaxAccounts).ToList(), now);
    }

    /// <summary>Drops this browser's entry for the account (its own counter paused).</summary>
    public void Forget(HttpContext http, string userId)
    {
        var entries = Read(http);
        if (entries.RemoveAll(e => string.Equals(e.U, userId, StringComparison.Ordinal)) > 0)
            Write(http, entries, clock.GetUtcNow());
    }

    private List<Entry> Read(HttpContext http)
    {
        if (!http.Request.Cookies.TryGetValue(Name, out var value) || string.IsNullOrEmpty(value))
            return [];
        try
        {
            return JsonSerializer.Deserialize<List<Entry>>(_protector.Unprotect(value)) ?? [];
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException)
        {
            return []; // a cookie from another key ring, or tampered with: no known device
        }
    }

    private void Write(HttpContext http, List<Entry> entries, DateTimeOffset now)
    {
        if (entries.Count == 0)
        {
            http.Response.Cookies.Delete(Name, Options(http, now));
            return;
        }
        http.Response.Cookies.Append(Name, _protector.Protect(JsonSerializer.Serialize(entries)), Options(http, now));
    }

    private CookieOptions Options(HttpContext http, DateTimeOffset now) => new()
    {
        Path = "/",
        Expires = now + Lifetime,
        HttpOnly = true,
        Secure = liveDeployment || http.Request.IsHttps,
        SameSite = SameSiteMode.Lax,
        IsEssential = true
    };

    /// <summary>A short digest of the password hash (the cookie is encrypted; this only tells an old password from a new one).</summary>
    private static string Fingerprint(ApplicationUser user)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(user.PasswordHash ?? string.Empty)))[..16];
}
