using System.Security.Cryptography;
using System.Text.Json;
using Madarik.Application.Common.Interfaces;
using Microsoft.AspNetCore.DataProtection;

namespace Madarik.Infrastructure.Security;

/// <summary>
/// Data Protection (not Security:AttachmentSigningKey): the key ring is already shared by every server, rotated, required
/// outside Development, and the payload is authenticated and encrypted. Expiry is checked against the injected
/// <see cref="TimeProvider"/>, so the time-limited protector (which reads the system clock) is not used.
/// </summary>
public sealed class CouponCodeSigner(IDataProtectionProvider dataProtection, TimeProvider clock) : ICouponCodeSigner
{
    public const string Purpose = "Madarik.CouponCode.v1";
    // A token can be posted again within this time (it is not single-use): replays are harmless because the create handler
    // refuses a code that already exists and the unique index on Code decides a race.
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(2);

    // A real token is a few hundred characters; anything longer is refused before it reaches Unprotect
    public const int MaxTokenLength = 1024;

    // Servers whose clocks differ a little must not refuse a token issued "in the future"
    private static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(5);

    private readonly IDataProtector _protector = dataProtection.CreateProtector(Purpose);

    private sealed record Payload(string C, string U, long I);

    public string Sign(string code, string userId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        return _protector.Protect(JsonSerializer.Serialize(new Payload(Normalize(code), userId, clock.GetUtcNow().UtcTicks)));
    }

    public bool IsValid(string code, string? token, string? userId)
    {
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(userId))
            return false;

        if (token.Length > MaxTokenLength)
            return false;

        Payload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<Payload>(_protector.Unprotect(token));
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException)
        {
            return false; // tampered, from another key ring, or not a token at all
        }

        if (payload is null)
            return false;

        var now = clock.GetUtcNow().UtcTicks;
        return string.Equals(payload.C, Normalize(code), StringComparison.Ordinal)
               && string.Equals(payload.U, userId, StringComparison.Ordinal)
               && payload.I <= now + ClockSkew.Ticks
               && now - payload.I <= Lifetime.Ticks;
    }

    // The create handler stores Trim().ToUpperInvariant(), so the token is bound to that same form
    private static string Normalize(string code) => code.Trim().ToUpperInvariant();
}
