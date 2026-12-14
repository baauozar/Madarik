using System.Net;
using System.Text.RegularExpressions;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Extensions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// Static files run through the real Program.cs pipeline (environment "Testing", EF InMemory). Only a URL that changes
/// with the file may be cached for a year: a ?v= content hash or a hashed esbuild chunk. A plain URL gets one day, so a
/// replaced sprite, favicon or share image reaches visitors. The pages must therefore point at versioned URLs, and the
/// font preloads must request exactly the URLs the stylesheet uses (otherwise the font is downloaded twice).
/// </summary>
public sealed partial class StaticFileCacheHeadersTests(StaticFileCacheHeadersTests.Site site) : IClassFixture<StaticFileCacheHeadersTests.Site>
{
    /// <summary>Uploads in a folder outside wwwroot, as in Production (Storage:UploadsPath).</summary>
    public sealed class Site : TestSite
    {
        public string UploadsRoot { get; } = Path.Combine(Path.GetTempPath(), $"madarik-uploads-{Guid.NewGuid():N}");

        protected override void ConfigureSettings(IWebHostBuilder builder)
            => builder.UseSetting("Storage:UploadsPath", UploadsRoot);

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (Directory.Exists(UploadsRoot))
                Directory.Delete(UploadsRoot, recursive: true);
        }
    }

    private static async Task<string?> CacheControlOf(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response.Headers.CacheControl?.ToString().Replace(" ", string.Empty, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/img/icons.svg")]
    [InlineData("/favicon.ico")]
    [InlineData("/img/og-default.png")]
    [InlineData("/js/boot.js")]
    public async Task PlainUrls_AreCachedForOneDay(string url)
    {
        using var client = site.Visitor();

        Assert.Equal(StaticFileCaching.OneDay, await CacheControlOf(client, url));
    }

    [Theory]
    [InlineData("/img/icons.svg?v=abc123")]
    [InlineData("/favicon.ico?v=abc123")]
    [InlineData("/js/boot.js?v=abc123")]
    public async Task VersionedUrls_AreImmutable(string url)
    {
        using var client = site.Visitor();

        Assert.Equal(StaticFileCaching.Immutable, await CacheControlOf(client, url));
    }

    [Theory]
    [InlineData("")]
    [InlineData("?v=abc123")]
    public async Task UploadedFiles_AreCachedForOneDay_NeverImmutable(string query)
    {
        // An uploaded avatar or thumbnail can be removed (or replaced under the same name by a restore); a year-long
        // immutable copy would outlive that in browsers and shared caches.
        using var client = site.Visitor();
        var folder = Path.Combine(site.UploadsRoot, "avatars");
        Directory.CreateDirectory(folder);
        var name = $"{Guid.NewGuid():N}.png";
        await File.WriteAllBytesAsync(Path.Combine(folder, name), [0x89, 0x50, 0x4E, 0x47]);

        Assert.Equal(StaticFileCaching.OneDay, await CacheControlOf(client, $"/uploads/avatars/{name}{query}"));
    }

    [GeneratedRegex("<use href=\"(/img/icons\\.svg\\?v=[^\"#]+)#")]
    private static partial Regex SpriteUse();

    [GeneratedRegex("<link rel=\"preload\" href=\"(/fonts/[^\"]+)\"")]
    private static partial Regex FontPreload();

    [Fact]
    public async Task PagesPointAtVersionedSpriteFaviconsAndShareImage()
    {
        using var client = site.Visitor();

        var html = await client.GetStringAsync("/about-us");
        var sprite = SpriteUse().Match(html);

        Assert.True(sprite.Success, "icons use the versioned sprite");
        Assert.Equal(StaticFileCaching.Immutable, await CacheControlOf(client, sprite.Groups[1].Value));
        Assert.Matches("<link rel=\"icon\" href=\"/favicon\\.ico\\?v=[^\"]+\"", html);
        Assert.Matches("<link rel=\"icon\" href=\"/img/favicon\\.svg\\?v=[^\"]+\"", html);
        Assert.Matches("<link rel=\"apple-touch-icon\" href=\"/img/apple-touch-icon\\.png\\?v=[^\"]+\"", html);
        Assert.Matches("<meta property=\"og:image\" content=\"https://[^\"]+/img/og-default\\.png\\?v=[^\"]+\"", html);
    }

    [Fact]
    public async Task FontPreloads_RequestTheExactUrlsTheStylesheetUses()
    {
        using var client = site.Visitor();

        var html = await client.GetStringAsync("/about-us");
        var css = await client.GetStringAsync(Regex.Match(html, "href=\"(/css/app\\.css\\?v=[^\"]+)\"").Groups[1].Value);
        var preloads = FontPreload().Matches(html).Select(m => m.Groups[1].Value).ToList();

        Assert.NotEmpty(preloads);
        Assert.All(preloads, url =>
        {
            Assert.Contains("?v=", url, StringComparison.Ordinal);
            Assert.Contains($"url({url})", css, StringComparison.Ordinal);
        });
        Assert.Equal(StaticFileCaching.Immutable, await CacheControlOf(client, preloads[0]));
    }
}
