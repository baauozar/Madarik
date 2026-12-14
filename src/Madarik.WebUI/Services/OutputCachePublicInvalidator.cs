using Madarik.Application.Common.Caching;
using Microsoft.AspNetCore.OutputCaching;

namespace Madarik.WebUI.Services;

/// <summary>
/// Carries out the public cache clearing for the Application layer: the "public" tag in the Output Cache. The store is wrapped by HybridAwareOutputCacheStore,
/// so the same clear also clears HybridCache data with the same tag and the admin statistics, and publishes it to the other servers when Redis exists.
/// </summary>
public sealed class OutputCachePublicInvalidator(IOutputCacheStore store) : IPublicCacheInvalidator
{
    public const string PublicTag = "public";

    public Task InvalidatePublicAsync(CancellationToken ct = default)
        => store.EvictByTagAsync(PublicTag, ct).AsTask();
}
