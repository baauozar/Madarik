using System.Security.Cryptography;
using System.Text;
using Madarik.Application.Common.Interfaces;
using Microsoft.Extensions.Configuration;

namespace Madarik.Infrastructure.Security;

/// <summary>
/// HMAC-SHA256 of a post's sender and text (<see cref="Application.Common.Security.RepeatedPost"/>) under a key
/// derived (HKDF) from the same signing secret as <see cref="NetworkKeyHasher"/>, with a label of its own, so the two
/// uses never share a key. Changing the secret only forgets the last 10 seconds of posts. Singleton.
/// </summary>
public sealed class RepeatedPostKeyHasher(byte[] secret) : IRepeatedPostKeyHasher
{
    private static readonly byte[] Label = Encoding.UTF8.GetBytes("madarik:repeated-post:v1");

    private readonly byte[] _key = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, info: Label);

    public static RepeatedPostKeyHasher FromConfiguration(IConfiguration configuration)
        => new(NetworkKeyHasher.SecretFrom(configuration));

    public string Hash(string text)
        => Convert.ToHexString(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(text)));
}
