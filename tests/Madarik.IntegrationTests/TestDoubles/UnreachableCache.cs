using Microsoft.Extensions.Caching.Distributed;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>A distributed cache that is down: every call throws, as Redis does when it cannot be reached.</summary>
public sealed class UnreachableCache : IDistributedCache
{
    private static InvalidOperationException Down() => new("No connection is active/available to service this operation.");

    public byte[]? Get(string key) => throw Down();

    public Task<byte[]?> GetAsync(string key, CancellationToken token = default) => throw Down();

    public void Set(string key, byte[] value, DistributedCacheEntryOptions options) => throw Down();

    public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default) => throw Down();

    public void Refresh(string key) => throw Down();

    public Task RefreshAsync(string key, CancellationToken token = default) => throw Down();

    public void Remove(string key) => throw Down();

    public Task RemoveAsync(string key, CancellationToken token = default) => throw Down();
}
