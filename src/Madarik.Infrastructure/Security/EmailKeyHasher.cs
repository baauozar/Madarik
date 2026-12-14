using System.Security.Cryptography;
using System.Text;
using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Common;
using Microsoft.Extensions.Configuration;

namespace Madarik.Infrastructure.Security;

/// <summary>
/// HMAC-SHA256 of the email under a key derived (HKDF) from the site's signing secret with a label of its own, like
/// <see cref="NetworkKeyHasher"/>. Changing that secret only restarts the sign-in windows and mail throttles. Singleton.
/// </summary>
public sealed class EmailKeyHasher(byte[] secret) : IEmailKeyHasher
{
    private static readonly byte[] Label = Encoding.UTF8.GetBytes("madarik:email-key:v1");

    private readonly byte[] _key = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, info: Label);

    public static EmailKeyHasher FromConfiguration(IConfiguration configuration) => new(NetworkKeyHasher.SecretFrom(configuration));

    /// <summary>A random key per process (tests and tools that build a counter by hand).</summary>
    public static EmailKeyHasher Random() => new(RandomNumberGenerator.GetBytes(32));

    public string Hash(string email) => HashOf(EmailSpelling.Canonical(email).ToUpperInvariant());

    public string HashMailbox(string email) => HashOf("mailbox:" + EmailSpelling.Mailbox(email));

    private string HashOf(string value) => Convert.ToHexString(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(value)));
}
