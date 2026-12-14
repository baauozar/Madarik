using Madarik.Application.Common.Interfaces;
using Madarik.Infrastructure.Caching;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>The real sign-in attempt counter on an in-memory store, for controllers built by hand in a test.</summary>
public static class SignInAttemptsFor
{
    /// <summary>The counter reads <paramref name="clock"/> for its windows and pauses; the store's own expiry only frees memory.</summary>
    public static ISignInAttemptCounter New(TimeProvider clock)
        => new DistributedSignInAttemptCounter(
            new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())),
            clock,
            NullLogger<DistributedSignInAttemptCounter>.Instance,
            TestEmailKeys.Instance);
}
