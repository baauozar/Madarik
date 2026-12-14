using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Madarik.Application.Common.Interfaces;
using Microsoft.AspNetCore.DataProtection;

namespace Madarik.Infrastructure.Security;

/// <summary>
/// The composer's send token, the pattern of <see cref="CouponCodeSigner"/>: Data Protection (shared key
/// ring, rotated, authenticated encryption), and expiry against the injected <see cref="TimeProvider"/>. The payload is a
/// random nonce, the admin's id, the issue time and the SHA-256 of the previewed fields. The token is not single-use by
/// itself: its nonce is, through the unique index on <c>OfficialEmails.SendNonce</c>.
/// </summary>
public sealed class MailSendTokenSigner(IDataProtectionProvider dataProtection, TimeProvider clock) : IMailSendTokenSigner
{
    public const string Purpose = "Madarik.MailSend.v1";
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);

    // A real token is a few hundred characters; anything longer is refused before it reaches Unprotect.
    public const int MaxTokenLength = 1024;

    // Servers whose clocks differ a little must not refuse a token issued "in the future".
    private static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(2);

    private readonly IDataProtector _protector = dataProtection.CreateProtector(Purpose);

    private sealed record Payload(Guid N, string U, long I, string H);

    public string Issue(string adminUserId, string draftHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(adminUserId);
        ArgumentException.ThrowIfNullOrWhiteSpace(draftHash);
        return _protector.Protect(JsonSerializer.Serialize(new Payload(Guid.NewGuid(), adminUserId, clock.GetUtcNow().UtcTicks, draftHash)));
    }

    public MailSendTokenCheck Check(string? token, string? adminUserId, string draftHash)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > MaxTokenLength || string.IsNullOrWhiteSpace(adminUserId)
            || string.IsNullOrWhiteSpace(draftHash))
            return new MailSendTokenCheck(MailSendTokenVerdict.Unreadable, Guid.Empty);

        Payload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<Payload>(_protector.Unprotect(token));
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException)
        {
            return new MailSendTokenCheck(MailSendTokenVerdict.Unreadable, Guid.Empty); // tampered, another key ring, or not a token
        }

        if (payload is null || payload.N == Guid.Empty || string.IsNullOrEmpty(payload.U) || string.IsNullOrEmpty(payload.H))
            return new MailSendTokenCheck(MailSendTokenVerdict.Unreadable, Guid.Empty);

        if (!string.Equals(payload.U, adminUserId, StringComparison.Ordinal))
            return new MailSendTokenCheck(MailSendTokenVerdict.OtherAdmin, Guid.Empty);

        var now = clock.GetUtcNow().UtcTicks;
        if (payload.I > now + ClockSkew.Ticks || now - payload.I > Lifetime.Ticks)
            return new MailSendTokenCheck(MailSendTokenVerdict.Expired, Guid.Empty);

        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(payload.H), Encoding.UTF8.GetBytes(draftHash)))
            return new MailSendTokenCheck(MailSendTokenVerdict.DraftChanged, Guid.Empty);

        return new MailSendTokenCheck(MailSendTokenVerdict.Valid, payload.N);
    }
}
