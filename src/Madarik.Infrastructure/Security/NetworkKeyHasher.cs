using System.Security.Cryptography;
using System.Text;
using Madarik.Application.Common.Interfaces;
using Microsoft.Extensions.Configuration;

namespace Madarik.Infrastructure.Security;

/// <summary>
/// HMAC-SHA256 of the client network under a key derived (HKDF) from the site's signing secret
/// (<c>Security:AttachmentSigningKey</c>, required outside Development and shared by every server), with a label of its
/// own, so the two uses never share a key and no new setting is needed. Changing that secret only restarts the hourly
/// per-network sign-up counts. Development without the secret uses a random key per process. Singleton.
/// </summary>
public sealed class NetworkKeyHasher(byte[] secret) : INetworkKeyHasher
{
    private const string SecretSetting = "Security:AttachmentSigningKey";
    private static readonly byte[] Label = Encoding.UTF8.GetBytes("madarik:signup-network:v1");

    private readonly byte[] _key = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, info: Label);

    public static NetworkKeyHasher FromConfiguration(IConfiguration configuration) => new(SecretFrom(configuration));

    /// <summary>
    /// The site's signing secret, the source of every keyed hash here (each derives its own key with its own label);
    /// a random key per process when it is not set (Development).
    /// </summary>
    public static byte[] SecretFrom(IConfiguration configuration)
        => configuration[SecretSetting] is { Length: >= 32 } value && !string.IsNullOrWhiteSpace(value)
            ? Encoding.UTF8.GetBytes(value)
            : RandomNumberGenerator.GetBytes(32);

    public string Hash(string network)
        => Convert.ToHexString(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(network)));
}
