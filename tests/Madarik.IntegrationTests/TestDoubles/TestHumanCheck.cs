using Madarik.Application.Common.Interfaces;
using Madarik.Infrastructure.Caching;
using Madarik.Infrastructure.HumanCheck;
using Madarik.WebUI.Services;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>The human check's request-side services built by hand, on Cloudflare's published test keys.</summary>
public static class TestHumanCheck
{
    public const string TestSiteKey = "1x00000000000000000000AA";
    public const string TestSecretKey = "1x0000000000000000000000000000000AA";

    public static IOptions<TurnstileOptions> Options(bool on, HumanCheckOutagePolicy onOutage = HumanCheckOutagePolicy.Allow)
        => Microsoft.Extensions.Options.Options.Create(new TurnstileOptions
        {
            SiteKey = TestSiteKey,
            SecretKey = TestSecretKey,
            Enabled = on,
            OnOutage = onOutage
        });

    /// <summary>The real throttle on an in-memory store, reading <paramref name="clock"/> for its windows.</summary>
    public static IRequestThrottle Throttle(TimeProvider clock)
        => new DistributedRequestThrottle(
            new MemoryDistributedCache(Microsoft.Extensions.Options.Options.Create(new MemoryDistributedCacheOptions())),
            clock,
            NullLogger<DistributedRequestThrottle>.Instance);

    public static HumanCheckGate Gate(
        IHumanCheckVerifier verifier, IRequestThrottle throttle, bool on = true,
        HumanCheckOutagePolicy onOutage = HumanCheckOutagePolicy.Allow, IActivityLogger? activity = null)
        => new(verifier, Options(on, onOutage), throttle, activity ?? new RecordingAudit(), NullLogger<HumanCheckGate>.Instance);

    public static SignInHumanCheck SignIn(
        HumanCheckGate gate, ISignInAttemptCounter attempts, IRequestThrottle throttle)
        => new(gate, attempts, throttle, TestNetworkKeys.Instance, NullLogger<SignInHumanCheck>.Instance);

    /// <summary>The sign-in check switched off, as the test host runs it: for controllers built by hand.</summary>
    public static SignInHumanCheck SignInOff()
    {
        var clock = TestClock.New();
        var throttle = Throttle(clock);
        return SignIn(Gate(new FakeHumanCheckVerifier(), throttle, on: false), SignInAttemptsFor.New(clock), throttle);
    }
}
