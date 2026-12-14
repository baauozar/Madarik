using System.Security.Cryptography;
using System.Text;
using Madarik.Application.Common.Interfaces;
using Madarik.WebUI.Formatting;
using Microsoft.Extensions.Caching.Hybrid;

namespace Madarik.WebUI.Services;

/// <summary>
/// The article page parses its body (<see cref="ArticleOutline.Build"/>) to number the headings. Anonymous visitors get
/// the output-cached page, but every signed-in view parsed the whole article again, so the result is kept here.
/// The key holds a hash of the HTML itself: an edited post gets a new key at once, even before an eviction reaches
/// this server, and the "public"/"blog" tags (cleared by every command that changes what visitors see) drop old entries.
/// The body is sanitized again before it is parsed: a post saved under an older sanitizer rule is served under today's.
/// </summary>
public sealed class ArticleOutlineCache
{
    private readonly HybridCache _cache;
    private readonly Func<string?, ArticleOutline> _build;

    public ArticleOutlineCache(HybridCache cache, IHtmlSanitizerService sanitizer)
        : this(cache, html => ArticleOutline.Build(sanitizer.Sanitize(html ?? string.Empty))) { }

    /// <summary>Tests pass a counting <paramref name="build"/> to see whether a request parsed the body or hit the cache.</summary>
    internal ArticleOutlineCache(HybridCache cache, Func<string?, ArticleOutline> build)
    {
        _cache = cache;
        _build = build;
    }

    private static readonly HybridCacheEntryOptions Options = new()
    {
        Expiration = TimeSpan.FromHours(1),
        LocalCacheExpiration = TimeSpan.FromHours(1)
    };

    internal static readonly string[] Tags = ["public", "blog"];

    // v2: v1 entries were parsed from the stored HTML without sanitizing it again.
    public static string KeyFor(Guid postId, string culture, string? html)
        => $"blog:outline:v2:{postId:N}:{culture}:{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(html ?? string.Empty)))[..32]}";

    public async ValueTask<ArticleOutline> GetAsync(Guid postId, string culture, string? html, CancellationToken ct = default)
        => await _cache.GetOrCreateAsync(
            KeyFor(postId, culture, html),
            (build: _build, html),
            static (state, _) => ValueTask.FromResult(state.build(state.html)),
            Options,
            Tags,
            ct);
}
