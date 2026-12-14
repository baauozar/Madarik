using System.Reflection;
using Madarik.Application.Common.Options;
using Madarik.WebUI.Controllers;
using Madarik.WebUI.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.OutputCaching;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// What the public cache accepts as a key: every illegal value used to be a new cache entry with no limit, and anything the page binds from outside the
/// query and route (a form body in a GET) was never part of the key.
/// </summary>
public sealed class PublicCacheKeyRulesTests
{
    private static IQueryCollection Query(string queryString) => new DefaultHttpContext { Request = { QueryString = new QueryString(queryString) } }.Request.Query;

    [Theory]
    [InlineData("")]
    [InlineData("?page=2")]
    [InlineData("?page=9999")]
    [InlineData("?category=data-engineering&page=3")]
    [InlineData("?category=%D8%A8%D9%8A%D8%A7%D9%86%D8%A7%D8%AA")]   // an Arabic slug
    [InlineData("?culture=ar")]
    [InlineData("?culture=en&page=2")]
    [InlineData("?utm_source=newsletter")]                           // not part of the key: no new entry either way
    public void CanonicalQueries_AreCacheable(string queryString)
        => Assert.True(PublicOutputCache.IsCanonicalQuery(Query(queryString)));

    /// <summary>
    /// The vary list is shared by every page on the policy, so a key a page never reads (?page=2 on the home page,
    /// ?sort=... on the blog) made one more full copy of the same page per value. Only the pages that read a key keep it.
    /// </summary>
    [Theory]
    [InlineData("/courses", "?category=web&sort=price-asc&price=free&page=2", true)]
    [InlineData("/blog", "?page=2", true)]
    [InlineData("/", "?utm_source=newsletter", true)]
    [InlineData("/", "?culture=en", true)]
    [InlineData("/", "?page=2", false)]
    [InlineData("/blog", "?category=web", false)]
    [InlineData("/blog", "?sort=price-asc", false)]
    [InlineData("/instructors", "?price=free", false)]
    [InlineData("/courses/clean-code", "?page=3", false)]
    public void AQueryKeyCounts_OnlyOnThePageThatReadsIt(string path, string queryString, bool cacheable)
        => Assert.Equal(cacheable, PublicOutputCache.UsesOnlyItsOwnKeys(new PathString(path), Query(queryString)));

    [Theory]
    [InlineData("?page=0001")]
    [InlineData("?page=0")]
    [InlineData("?page=10000")]
    [InlineData("?page=")]
    [InlineData("?page=1%0A")]                // $ would accept a trailing new line
    [InlineData("?page=-1")]
    [InlineData("?category=Data")]
    [InlineData("?category=")]
    [InlineData("?category=a%20b")]
    [InlineData("?culture=fr")]
    [InlineData("?culture=AR")]
    [InlineData("?culture=ar-SA")]
    [InlineData("?ui-culture=ar")]
    [InlineData("?culture=en&ui-culture=ar")]
    [InlineData("?UI-CULTURE=ar")]
    [InlineData("?page=2&page=3")]
    [InlineData("?page=2&PAGE=2")]
    [InlineData("?utm=1&utm=2")]
    public void NonCanonicalQueries_AreNeverLookedUpOrStored(string queryString)
        => Assert.False(PublicOutputCache.IsCanonicalQuery(Query(queryString)));

    [Theory]
    [InlineData("/")]
    [InlineData("/courses")]
    [InlineData("/courses/data-engineering")]
    [InlineData("/courses/هندسة-البيانات")]
    [InlineData("/instructors/0196f2a4-7c1e-7b3a-9c2d-1e2f3a4b5c6d")]
    [InlineData("/sitemap.xml")]
    [InlineData("/about-us")]
    public void CanonicalPaths_AreCacheable(string path)
        => Assert.True(PublicOutputCache.IsCanonicalPath(new PathString(path)));

    // Request.Path is already decoded: %20 arrives as a space, %E3%80%80 as U+3000.
    [Theory]
    [InlineData("/courses/data-engineering ")]              // %20
    [InlineData("/courses/data-engineering\t")]             // %09
    [InlineData("/courses/data-engineering　")]         // ideographic space
    [InlineData("/courses/ data-engineering")]
    [InlineData("/courses/data­engineering")]          // soft hyphen: SQL collation ignores it
    [InlineData("/courſes/data-engineering")]          // long s: routing matches it with s
    [InlineData("/ınstructors")]                       // dotless i: routing matches it with i
    [InlineData("/courses/Data-Engineering")]
    [InlineData("/courses/")]
    [InlineData("//courses")]
    [InlineData("/courses//x")]
    [InlineData("/instructors/{0196f2a4-7c1e-7b3a-9c2d-1e2f3a4b5c6d}")]
    [InlineData("/instructors/(0196f2a4-7c1e-7b3a-9c2d-1e2f3a4b5c6d)")]
    [InlineData("/courses/a%2Fb")]                          // an encoded slash stays encoded
    [InlineData("")]
    public void NonCanonicalPaths_AreNeverLookedUpOrStored(string path)
        => Assert.False(PublicOutputCache.IsCanonicalPath(new PathString(path.Length == 0 ? null : path)));

    [Fact]
    public async Task Policy_TurnsOffLookupAndStorage_ForANonCanonicalPath()
    {
        var context = new OutputCacheContext { HttpContext = new DefaultHttpContext { Request = { Path = "/courses/data-engineering　" } } };
        context.AllowCacheLookup = true;
        context.AllowCacheStorage = true;

        await new CanonicalQueryOnlyCachePolicy().CacheRequestAsync(context, default);

        Assert.False(context.AllowCacheLookup);
        Assert.False(context.AllowCacheStorage);
    }

    [Theory]
    [InlineData("?q=sql", true)]
    [InlineData("?q=", true)]
    [InlineData("?q=%20%20", true)]
    [InlineData("?s=", true)]
    [InlineData("?S=x", true)]
    [InlineData("?page=2", false)]
    [InlineData("", false)]
    public void PresenceOfQOrS_IsASearch(string queryString, bool isSearch)
        => Assert.Equal(isSearch, PublicOutputCache.IsSearch(Query(queryString)));

    [Theory]
    [InlineData("?q=%20")]
    [InlineData("?page=0001")]
    [InlineData("?culture=xx")]
    public async Task Policy_TurnsOffLookupAndStorage_ForSearchesAndNonCanonicalQueries(string queryString)
    {
        var context = new OutputCacheContext { HttpContext = new DefaultHttpContext { Request = { Path = "/courses", QueryString = new QueryString(queryString) } } };
        context.AllowCacheLookup = true;
        context.AllowCacheStorage = true;

        await new CanonicalQueryOnlyCachePolicy().CacheRequestAsync(context, default);

        Assert.False(context.AllowCacheLookup);
        Assert.False(context.AllowCacheStorage);
    }

    [Fact]
    public async Task Policy_KeepsLookupAndStorage_ForACanonicalPathAndQuery()
    {
        var context = new OutputCacheContext { HttpContext = new DefaultHttpContext { Request = { Path = "/courses", QueryString = new QueryString("?page=2&culture=ar") } } };
        context.AllowCacheLookup = true;
        context.AllowCacheStorage = true;

        await new CanonicalQueryOnlyCachePolicy().CacheRequestAsync(context, default);

        Assert.True(context.AllowCacheLookup);
        Assert.True(context.AllowCacheStorage);
    }

    [Fact]
    public async Task PageMarkedNotStored_IsServedButNotStored()
    {
        var http = new DefaultHttpContext();
        var context = new OutputCacheContext { HttpContext = http, AllowCacheStorage = true };
        PublicOutputCache.DoNotStore(http);

        await new CanonicalQueryOnlyCachePolicy().ServeResponseAsync(context, default);

        Assert.False(context.AllowCacheStorage);
    }

    [Theory]
    [InlineData(null, null, 1, "/courses")]
    [InlineData("", "", 2, "/courses?page=2")]
    [InlineData("data", null, 1, "/courses?category=data")]
    [InlineData("data", "sql server", 3, "/courses?category=data&q=sql%20server&page=3")]
    public void CatalogueLinks_CarryOnlyNonEmptyKeys(string? category, string? q, int page, string expected)
        => Assert.Equal(expected, PublicOutputCache.CatalogUrl(category, q, page));

    /// <summary>
    /// MVC bound fields from a form body in a GET before the route and query, and the cache key does not see it: every parameter in a cached action is bound from
    /// the query or route explicitly.
    /// </summary>
    [Fact]
    public void OutputCachedActions_BindOnlyFromQueryOrRoute()
    {
        var actions = typeof(HomeController).Assembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(m => m.GetCustomAttribute<OutputCacheAttribute>() is not null)
            .ToList();

        Assert.Contains(actions, m => m.DeclaringType == typeof(CoursesController) && m.Name == nameof(CoursesController.Details));
        foreach (var action in actions)
        {
            foreach (var parameter in action.GetParameters().Where(p => p.ParameterType != typeof(CancellationToken)))
            {
                var source = parameter.GetCustomAttributes().OfType<IBindingSourceMetadata>().SingleOrDefault()?.BindingSource;
                Assert.True(source == BindingSource.Query || source == BindingSource.Path,
                    $"{action.DeclaringType!.Name}.{action.Name}({parameter.Name}) must be [FromQuery] or [FromRoute].");
            }
        }
    }

    [Theory]
    [InlineData("https://madarik.example", true)]
    [InlineData("https://madarik.example/", true)]
    [InlineData("https://www.madarik.example:8443", true)]
    [InlineData("http://madarik.example", false)]
    [InlineData("https://localhost:7150", false)]
    [InlineData("https://127.0.0.1", false)]
    [InlineData("https://[::1]", false)]
    [InlineData("https://user:pass@madarik.example", false)]
    [InlineData("https://madarik.example/?x=1", false)]
    [InlineData("/relative", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void PublicBaseUrl_OutsideDevelopment_MustBeAPublicHttpsAddress(string? value, bool valid)
        => Assert.Equal(valid, AppOptions.IsPublicHttpsUrl(value));
}
