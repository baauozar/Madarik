using System.Security.Cryptography;
using System.Text;
using Madarik.Application.Common.Security;
using Madarik.Infrastructure.Caching;
using Madarik.Infrastructure.Security;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// F17: the sign-in and mail throttle keys held a plain SHA-256 of the email, so anyone who could read the shared store
/// could hash a guessed address and see whether it had a key there. The key is now an HMAC under a secret of the site's.
/// </summary>
public sealed class EmailKeysAreKeyedHashesTests
{
    private const string Email = "sara@example.com";

    private static IEnumerable<string> PlainDigests(string email)
    {
        foreach (var spelling in new[] { email, email.ToUpperInvariant(), email.ToLowerInvariant() })
        {
            var digest = SHA256.HashData(Encoding.UTF8.GetBytes(spelling));
            yield return Convert.ToHexString(digest);
            yield return Convert.ToHexStringLower(digest);
            yield return Convert.ToBase64String(digest);
        }
    }

    [Fact]
    public void TheKey_DependsOnTheSecret_NotOnTheAddressAlone()
    {
        var site = new EmailKeyHasher(Encoding.UTF8.GetBytes("first-signing-secret-of-at-least-32-chars"));
        var other = new EmailKeyHasher(Encoding.UTF8.GetBytes("other-signing-secret-of-at-least-32-chars"));

        Assert.NotEqual(site.Hash(Email), other.Hash(Email));
        Assert.Equal(site.Hash(Email), site.Hash("  Sara@Example.COM "));   // one key per address, whatever the spelling
        Assert.DoesNotContain(site.Hash(Email), PlainDigests(Email), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TheSignInCounter_StoresNoPlainDigestOfTheEmail()
    {
        var store = new KeyRecordingCache();
        var counter = new DistributedSignInAttemptCounter(store, TestClock.New(), NullLogger<DistributedSignInAttemptCounter>.Instance, TestEmailKeys.Instance);

        Assert.True((await counter.TryReserveAsync(SignInAttemptKeys.Email(Email))).Granted);

        Assert.NotEmpty(store.Keys);
        Assert.All(store.Keys, key =>
        {
            Assert.DoesNotContain(Email, key, StringComparison.OrdinalIgnoreCase);
            foreach (var digest in PlainDigests(Email))
                Assert.DoesNotContain(digest, key, StringComparison.OrdinalIgnoreCase);
        });
    }
}
