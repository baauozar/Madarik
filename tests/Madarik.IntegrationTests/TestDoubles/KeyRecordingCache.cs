using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>An in-memory distributed cache that remembers every key read or written, to check what reaches a shared store.</summary>
public sealed class KeyRecordingCache : IDistributedCache
{
    private readonly MemoryDistributedCache _inner = new(Options.Create(new MemoryDistributedCacheOptions()));
    public HashSet<string> Keys { get; } = [];

    public byte[]? Get(string key) { Keys.Add(key); return _inner.Get(key); }
    public Task<byte[]?> GetAsync(string key, CancellationToken token = default) { Keys.Add(key); return _inner.GetAsync(key, token); }
    public void Refresh(string key) => _inner.Refresh(key);
    public Task RefreshAsync(string key, CancellationToken token = default) => _inner.RefreshAsync(key, token);
    public void Remove(string key) => _inner.Remove(key);
    public Task RemoveAsync(string key, CancellationToken token = default) => _inner.RemoveAsync(key, token);
    public void Set(string key, byte[] value, DistributedCacheEntryOptions options) { Keys.Add(key); _inner.Set(key, value, options); }
    public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options, CancellationToken token = default)
    { Keys.Add(key); return _inner.SetAsync(key, value, options, token); }
}
