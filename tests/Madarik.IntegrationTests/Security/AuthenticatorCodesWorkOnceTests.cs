using Madarik.Infrastructure.Identity;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// RFC 6238 section 5.2: a verifier must not accept the same one-time code twice. Identity accepted a code again for as
/// long as it stayed in its window (about 2.5 minutes), and the e2e lifecycle spec relied on that.
/// </summary>
public sealed class AuthenticatorCodesWorkOnceTests(TestSite site) : IClassFixture<TestSite>
{
    private const string Password = "Current-Pass-2026!";

    private static ReplayProtectedAuthenticatorTokenProvider Provider()
    {
        var local = new LocalUsedOneTimeCodes(TimeProvider.System);
        return new(local, local, NullLogger<ReplayProtectedAuthenticatorTokenProvider>.Instance);
    }

    /// <summary>The shared store during a Redis outage: every call throws, and the keys it was given are kept.</summary>
    private sealed class UnreachableStore : IUsedOneTimeCodes
    {
        public List<string> Keys { get; } = [];
        public Task<bool> TryClaimAsync(string key, TimeSpan memory, CancellationToken ct = default)
        {
            Keys.Add(key);
            throw new InvalidOperationException("No connection is active/available to service this operation.");
        }
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Lines.Add(formatter(state, exception) + " " + exception?.Message);
    }

    private static async Task<(IdentityTestHost Host, string Key)> WithAuthenticatorAsync()
    {
        var host = await IdentityTestHost.CreateAsync(Password);
        await host.Users.ResetAuthenticatorKeyAsync(host.User);
        return (host, (await host.Users.GetAuthenticatorKeyAsync(host.User))!);
    }

    [Fact]
    public async Task ACode_IsAcceptedOnce()
    {
        var (host, key) = await WithAuthenticatorAsync();
        var provider = Provider();
        var code = Totp.Code(key);

        Assert.True(await provider.ValidateAsync("TwoFactor", code, host.Users, host.User));
        Assert.False(await provider.ValidateAsync("TwoFactor", code, host.Users, host.User));
        // The next step's code is a different code: still accepted.
        Assert.True(await provider.ValidateAsync("TwoFactor", Totp.Code(key, stepOffset: 1), host.Users, host.User));
    }

    /// <summary>
    /// Identity reads the code as a number, so " 123456", "0123456" or "+123456" were the same code under another replay
    /// key: each spelling could be used once more. Only six ASCII digits are accepted now.
    /// </summary>
    [Fact]
    public async Task AnotherSpellingOfAUsedCode_IsNotASecondUse()
    {
        var (host, key) = await WithAuthenticatorAsync();
        var provider = Provider();
        var code = Totp.Code(key);
        Assert.True(await provider.ValidateAsync("TwoFactor", code, host.Users, host.User));

        foreach (var variant in new[] { " " + code, code + " ", "0" + code, "+" + code, "00" + code })
            Assert.False(await provider.ValidateAsync("TwoFactor", variant, host.Users, host.User), $"'{variant}' was accepted.");
    }

    [Theory]
    [InlineData("123456", true)]
    [InlineData("12345", false)]
    [InlineData("1234567", false)]
    [InlineData(" 23456", false)]
    [InlineData("+12345", false)]
    [InlineData("١٢٣٤٥٦", false)]
    [InlineData(null, false)]
    public void OnlySixAsciiDigits_AreACanonicalCode(string? token, bool canonical)
        => Assert.Equal(canonical, ReplayProtectedAuthenticatorTokenProvider.IsCanonical(token));

    [Fact]
    public async Task AWrongGuess_DoesNotUseUpTheRealCode()
    {
        var (host, key) = await WithAuthenticatorAsync();
        var provider = Provider();
        var code = Totp.Code(key);
        var wrong = code == "000000" ? "111111" : "000000";

        Assert.False(await provider.ValidateAsync("TwoFactor", wrong, host.Users, host.User));
        Assert.True(await provider.ValidateAsync("TwoFactor", code, host.Users, host.User));
    }

    [Fact]
    public void TheSite_UsesTheReplayProtectedProvider()
    {
        var tokens = site.Services.GetRequiredService<IOptions<IdentityOptions>>().Value.Tokens;
        Assert.Equal(typeof(ReplayProtectedAuthenticatorTokenProvider), tokens.ProviderMap[tokens.AuthenticatorTokenProvider].ProviderType);
    }

    [Fact]
    public async Task WhenTheSharedStoreIsDown_TheCodeIsStillRefusedTwiceOnOneServer_AndNoLogHoldsIt()
    {
        var (host, key) = await WithAuthenticatorAsync();
        var shared = new UnreachableStore();
        var log = new CapturingLogger<ReplayProtectedAuthenticatorTokenProvider>();
        var provider = new ReplayProtectedAuthenticatorTokenProvider(new LocalUsedOneTimeCodes(TimeProvider.System), shared, log);
        var code = Totp.Code(key);

        Assert.True(await provider.ValidateAsync("TwoFactor", code, host.Users, host.User));
        Assert.False(await provider.ValidateAsync("TwoFactor", code, host.Users, host.User));

        Assert.NotEmpty(log.Lines);
        Assert.All(log.Lines, line => Assert.DoesNotContain(code, line, StringComparison.Ordinal));
        Assert.All(shared.Keys, k => Assert.DoesNotContain(code, k, StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheLocalMemory_IsPerKey_AndForgetsAfterItsWindow()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.Zero));
        var memory = new LocalUsedOneTimeCodes(clock);
        var first = UsedOneTimeCodeKeys.Authenticator("user-a", "123456");

        Assert.True(await memory.TryClaimAsync(first, ReplayProtectedAuthenticatorTokenProvider.UsedCodeMemory));
        Assert.False(await memory.TryClaimAsync(first, ReplayProtectedAuthenticatorTokenProvider.UsedCodeMemory));
        // Another account may use the same digits.
        Assert.True(await memory.TryClaimAsync(UsedOneTimeCodeKeys.Authenticator("user-b", "123456"), ReplayProtectedAuthenticatorTokenProvider.UsedCodeMemory));

        clock.Advance(ReplayProtectedAuthenticatorTokenProvider.UsedCodeMemory + TimeSpan.FromSeconds(1));
        Assert.True(await memory.TryClaimAsync(first, ReplayProtectedAuthenticatorTokenProvider.UsedCodeMemory));
    }

    [Fact]
    public async Task ManyClaimsAtOnce_ExactlyOneWins()
    {
        var memory = new LocalUsedOneTimeCodes(TimeProvider.System);
        var key = UsedOneTimeCodeKeys.Authenticator("user-a", "654321");
        var results = await Task.WhenAll(Enumerable.Range(0, 32).Select(_ => Task.Run(() => memory.TryClaimAsync(key, TimeSpan.FromMinutes(3)))));
        Assert.Equal(1, results.Count(r => r));
    }

    [Fact]
    public void TheKey_IsADigest_NotTheCode()
        => Assert.DoesNotContain("123456", UsedOneTimeCodeKeys.Authenticator("user-a", "123456"), StringComparison.Ordinal);

    [Madarik.IntegrationTests.Infrastructure.RedisFact]
    public async Task TwoServersOnOneRedis_ClaimingTheSameCode_OnlyOneWins()
    {
        var serverA = new RedisUsedOneTimeCodes(Madarik.Infrastructure.Caching.RedisScaleOut.CreateConnection(Madarik.IntegrationTests.Infrastructure.RedisFactAttribute.Connection!).Value);
        var serverB = new RedisUsedOneTimeCodes(Madarik.Infrastructure.Caching.RedisScaleOut.CreateConnection(Madarik.IntegrationTests.Infrastructure.RedisFactAttribute.Connection!).Value);
        var key = UsedOneTimeCodeKeys.Authenticator(Guid.NewGuid().ToString(), "123456");

        var results = await Task.WhenAll(
            Enumerable.Range(0, 16).Select(i => (i % 2 == 0 ? serverA : serverB).TryClaimAsync(key, TimeSpan.FromMinutes(3))));

        Assert.Equal(1, results.Count(r => r));
    }
}
