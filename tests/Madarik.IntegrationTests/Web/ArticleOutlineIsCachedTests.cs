using Madarik.WebUI.Formatting;
using Madarik.WebUI.Services;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// Signed-in readers are not served the output-cached article, so the parsed body is cached per post, language and
/// content: an edit changes the key at once, and clearing the "public" tag drops the entry. A counting parser shows
/// whether each request parsed the body or was served from the cache; the cache fills its own entries.
/// </summary>
public sealed class ArticleOutlineIsCachedTests
{
    private static readonly Guid PostId = Guid.CreateVersion7();
    private const string Body = "<h2>One</h2><p>Text</p><h2>Two</h2>";

    private static ServiceProvider Services() => new ServiceCollection().AddHybridCache().Services.BuildServiceProvider();

    private sealed class CountingParser
    {
        public int Runs { get; private set; }

        public ArticleOutline Build(string? html)
        {
            Runs++;
            return ArticleOutline.Build(html);
        }
    }

    [Fact]
    public async Task TheSameContent_IsServedFromTheCache()
    {
        using var services = Services();
        var parser = new CountingParser();
        var cache = new ArticleOutlineCache(services.GetRequiredService<HybridCache>(), parser.Build);

        await cache.GetAsync(PostId, "en", Body);
        var second = await cache.GetAsync(PostId, "en", Body);

        Assert.Equal(1, parser.Runs);
        Assert.Equal(["One", "Two"], second.Toc.Select(t => t.Text));
    }

    [Fact]
    public async Task EditedContent_OrTheOtherLanguage_IsParsedAfresh()
    {
        using var services = Services();
        var parser = new CountingParser();
        var cache = new ArticleOutlineCache(services.GetRequiredService<HybridCache>(), parser.Build);
        await cache.GetAsync(PostId, "en", Body);

        var edited = await cache.GetAsync(PostId, "en", Body + "<h2>Three</h2>");
        var arabic = await cache.GetAsync(PostId, "ar", Body);

        Assert.Equal(3, parser.Runs);
        Assert.Equal(["s1", "s2", "s3"], edited.Toc.Select(t => t.Id));
        Assert.Equal(["One", "Two"], arabic.Toc.Select(t => t.Text));
    }

    [Theory]
    [InlineData("public")]
    [InlineData("blog")]
    public async Task ClearingAPublicTag_DropsTheCachedOutline(string tag)
    {
        using var services = Services();
        var hybrid = services.GetRequiredService<HybridCache>();
        var parser = new CountingParser();
        var cache = new ArticleOutlineCache(hybrid, parser.Build);
        await cache.GetAsync(PostId, "en", Body);

        await hybrid.RemoveByTagAsync(tag);
        var outline = await cache.GetAsync(PostId, "en", Body);

        Assert.Equal(2, parser.Runs);
        Assert.Equal(["One", "Two"], outline.Toc.Select(t => t.Text));
    }
}
