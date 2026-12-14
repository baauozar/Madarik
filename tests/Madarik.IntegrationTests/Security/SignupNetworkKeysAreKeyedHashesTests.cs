using System.Security.Cryptography;
using System.Text;
using Madarik.Infrastructure.Security;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// The per-network sign-up throttle key used to be a plain SHA-256 of the IP: anyone who could read the shared store
/// (Redis) could recover every IPv4 address by hashing all 2^32 of them. Now HMAC-SHA256 under a key derived from the
/// site's signing secret, which every server shares, so the seats are counted the same on all of them.
/// </summary>
public sealed class SignupNetworkKeysAreKeyedHashesTests
{
    private const string Secret = "a-production-signing-secret-of-32-plus-chars";

    private static IConfiguration Config(string? secret)
        => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Security:AttachmentSigningKey"] = secret }).Build();

    [Fact]
    public void TwoServersWithTheSameSecret_HashANetworkTheSameWay()
    {
        var serverA = NetworkKeyHasher.FromConfiguration(Config(Secret));
        var serverB = NetworkKeyHasher.FromConfiguration(Config(Secret));

        Assert.Equal(serverA.Hash("203.0.113.7"), serverB.Hash("203.0.113.7"));
        Assert.Equal(64, serverA.Hash("203.0.113.7").Length);
        Assert.NotEqual(serverA.Hash("203.0.113.7"), serverA.Hash("203.0.113.8"));
    }

    [Fact]
    public void TheHash_IsNotThePlainSha256_AndChangesWithTheSecret()
    {
        const string network = "2001:db8:1:2::/64";
        var hash = NetworkKeyHasher.FromConfiguration(Config(Secret)).Hash(network);

        Assert.NotEqual(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(network))), hash);
        Assert.NotEqual(hash, NetworkKeyHasher.FromConfiguration(Config(Secret + "-rotated")).Hash(network));
    }

    [Fact]
    public void TheKey_IsDerivedForThisUseOnly_NotTheSigningSecretItself()
    {
        const string network = "203.0.113.7";
        var withRawSecret = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(Secret), Encoding.UTF8.GetBytes(network)));

        Assert.NotEqual(withRawSecret, NetworkKeyHasher.FromConfiguration(Config(Secret)).Hash(network));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("too-short")]
    public void WithoutAUsableSecret_DevelopmentGetsARandomKeyPerProcess(string? secret)
    {
        var first = NetworkKeyHasher.FromConfiguration(Config(secret));
        var second = NetworkKeyHasher.FromConfiguration(Config(secret));

        Assert.Equal(first.Hash("203.0.113.7"), first.Hash("203.0.113.7"));
        Assert.NotEqual(first.Hash("203.0.113.7"), second.Hash("203.0.113.7"));
    }
}
