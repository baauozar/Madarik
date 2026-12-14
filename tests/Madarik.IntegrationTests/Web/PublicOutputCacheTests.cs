using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// The public page cache never stored any page: _Toast reads TempData on every page, and CookieTempDataProvider sends
/// "Set-Cookie: delete" even when the visitor has no cookie, and OutputCache does not store any response with Set-Cookie.
/// </summary>
public sealed class PublicOutputCacheTests
{
    private const string TempDataCookie = ".AspNetCore.Mvc.CookieTempDataProvider";

    private static ITempDataProvider Provider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection().UseEphemeralDataProtectionProvider();
        services.AddControllersWithViews();
        services.AddQuietTempDataCookies();
        return services.BuildServiceProvider().GetRequiredService<ITempDataProvider>();
    }

    private static DefaultHttpContext Context(string? requestCookie = null)
    {
        var context = new DefaultHttpContext();
        if (requestCookie is not null)
            context.Request.Headers.Cookie = requestCookie;
        return context;
    }

    [Fact]
    public void EmptyTempData_WithoutCookieInRequest_SendsNoSetCookie()
    {
        var context = Context();
        Provider().SaveTempData(context, new Dictionary<string, object>());
        Assert.True(Microsoft.Extensions.Primitives.StringValues.IsNullOrEmpty(context.Response.Headers.SetCookie));
    }

    [Fact]
    public void EmptyTempData_WithCookieInRequest_StillDeletesIt()
    {
        var context = Context($"{TempDataCookie}=old");
        Provider().SaveTempData(context, new Dictionary<string, object>());
        var setCookie = context.Response.Headers.SetCookie.ToString();
        Assert.Contains(TempDataCookie + "=;", setCookie);
        Assert.Contains("1970", setCookie);
    }

    [Fact]
    public void TempDataWithValues_IsStillWritten()
    {
        var context = Context();
        Provider().SaveTempData(context, new Dictionary<string, object> { ["ToastNotice"] = "Saved" });
        Assert.Contains(TempDataCookie + "=", context.Response.Headers.SetCookie.ToString());
        Assert.DoesNotContain("1970", context.Response.Headers.SetCookie.ToString());
    }

    [Fact]
    public async Task VisitorCarryingAToast_SkipsTheCache()
    {
        // The cached copy carries no notice and does not clear the cookie: someone with TempData must pass through to the live page.
        var cache = new OutputCacheContext { HttpContext = Context($"{TempDataCookie}=pending") };
        await new AnonymousOnlyOutputCachePolicy().CacheRequestAsync(cache, default);
        Assert.False(cache.AllowCacheLookup);
        Assert.False(cache.AllowCacheStorage);
    }

    [Fact]
    public async Task SignedInVisitor_SkipsTheCache()
    {
        var cache = new OutputCacheContext { HttpContext = Context("Madarik.Identity=abc") };
        await new AnonymousOnlyOutputCachePolicy().CacheRequestAsync(cache, default);
        Assert.False(cache.AllowCacheLookup);
        Assert.False(cache.AllowCacheStorage);
    }

    [Fact]
    public async Task AnonymousVisitor_UsesTheCache()
    {
        // The language cookie does not bypass the cache: the page language is part of the key (a bare URL is Arabic, or English with the cookie).
        var cache = new OutputCacheContext { HttpContext = Context(EnglishPages.Cookie) };
        cache.AllowCacheLookup = true;
        cache.AllowCacheStorage = true;
        await new AnonymousOnlyOutputCachePolicy().CacheRequestAsync(cache, default);
        Assert.True(cache.AllowCacheLookup);
        Assert.True(cache.AllowCacheStorage);
    }
}
