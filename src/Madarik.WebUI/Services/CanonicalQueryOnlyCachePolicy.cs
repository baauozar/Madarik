using Microsoft.AspNetCore.OutputCaching;

namespace Madarik.WebUI.Services;

/// <summary>
/// The cache accepts only the canonical form. A path outside <see cref="PublicOutputCache.IsCanonicalPath"/>, a search result (the key q or s, even empty) and a non-canonical query (page=0001, a category of any shape,
/// a culture other than ar/en, a duplicated key, a key the page does not read such as ?page= on the home page) are neither read from the cache nor stored: every new value used to be a whole page copy in memory
/// or Redis with no limit. The "search" policy limit protects the database from search instead. And what the page marks with
/// <see cref="PublicOutputCache.DoNotStore"/> (a category that does not exist, a page after the last) is served and not stored.
/// </summary>
public sealed class CanonicalQueryOnlyCachePolicy : IOutputCachePolicy
{
    public ValueTask CacheRequestAsync(OutputCacheContext context, CancellationToken cancellation)
    {
        var request = context.HttpContext.Request;
        var query = request.Query;
        if (!PublicOutputCache.IsCanonicalPath(request.Path) || PublicOutputCache.IsSearch(query) || !PublicOutputCache.IsCanonicalQuery(query) ||
            !PublicOutputCache.UsesOnlyItsOwnKeys(request.Path, query))
        {
            context.AllowCacheLookup = false;
            context.AllowCacheStorage = false;
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask ServeFromCacheAsync(OutputCacheContext context, CancellationToken cancellation)
        => ValueTask.CompletedTask;

    public ValueTask ServeResponseAsync(OutputCacheContext context, CancellationToken cancellation)
    {
        if (PublicOutputCache.IsMarkedNotStored(context.HttpContext))
            context.AllowCacheStorage = false;

        return ValueTask.CompletedTask;
    }
}
