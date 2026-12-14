using System.Security.Claims;
using System.Threading.RateLimiting;
using Madarik.Application.Common.Diagnostics;
using Madarik.Domain.Constants;
using Madarik.WebUI.Controllers;
using Madarik.WebUI.Helpers;
using Madarik.WebUI.Services;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Localization;

namespace Madarik.WebUI.Extensions;

/// <summary>
/// An endpoint that counts every request as a search even without q (live search: every keystroke reaches the database with no cache).
/// Catalog and blog pages do not carry it: browsing them without q/s comes from the cache copy and is not limited.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class CountsEveryRequestAsSearchAttribute : Attribute;

public static class RateLimitingExtensions
{
    /// <summary>
    /// Every rate-limit policy of the site, each registered once (the same name twice throws at startup): "forms",
    /// "segmented" and the global ceiling, "search", "certificate-pdf", and "verify-cert" + "auth" below; plus the coupon
    /// budget, which is a filter rather than a policy.
    /// </summary>
    public static IServiceCollection AddSiteRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddRoleBasedRateLimiting(configuration);
        services.AddSearchRateLimiting(configuration); // "search": catalogue/blog/live search with q or s, per IP
        services.AddCertificatePdfRateLimiting(configuration); // "certificate-pdf": /verify/{code}/pdf, per IP
        services.AddCouponPreviewRateLimiting(configuration); // coupon budget: checkout preview and payment with a couponCode, per account
        services.Configure<RateLimiterOptions>(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.AddPolicy("verify-cert", httpContext => PerIpPerMinute($"verify:{SecuritySanitizer.GetRateLimitPartition(httpContext)}", 10));

            // Sign-in, two-factor verification and password/email change: 5 per minute per IP (the lockout after 5 attempts protects each account,
            // and this slows down trying one password against many accounts). Development raises it in appsettings so Playwright tests do not stall.
            var authPermitLimit = Math.Max(1, configuration.GetValue("RateLimiting:AuthPerMinute", 5));
            o.AddPolicy("auth", httpContext => PerIpPerMinute($"auth:{SecuritySanitizer.GetRateLimitPartition(httpContext)}", authPermitLimit));
        });
        return services;
    }

    private static RateLimitPartition<string> PerIpPerMinute(string partitionKey, int permitLimit)
        => RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permitLimit,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        });

    /// <summary>The search policy: q or s in the request (catalog, blog and live search), per IP.</summary>
    public const string SearchPolicy = "search";

    /// <summary>
    /// A search result is not stored in the cache (every new text reaches the database), so it is the cheapest way to flood the database.
    /// RateLimiting:SearchPerMinute (30 per IP by default; appsettings.Development.json raises it for Playwright tests).
    /// </summary>
    public static IServiceCollection AddSearchRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        var permitLimit = Math.Max(1, configuration.GetValue("RateLimiting:SearchPerMinute", 30));
        services.Configure<RateLimiterOptions>(options => options.AddPolicy(SearchPolicy, httpContext =>
            IsSearchRequest(httpContext)
                ? RateLimitPartition.GetFixedWindowLimiter(
                    $"search:{SecuritySanitizer.GetRateLimitPartition(httpContext)}",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = permitLimit,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    })
                : RateLimitPartition.GetNoLimiter("search:browse")));
        return services;
    }

    /// <summary>The certificate PDF download policy: /verify/{code}/pdf, per IP.</summary>
    public const string CertificatePdfPolicy = "certificate-pdf";

    /// <summary>
    /// Every new code generates a PDF (heavy work and a file on disk). The global limit in QuestPdfCertificateGenerator (30 per minute per server)
    /// protects the server, but one address could use it all up and make downloads fail for everyone. This per-IP limit sits in front of it
    /// (RateLimiting:CertificatePdfPerMinute, default 5).
    /// </summary>
    public static IServiceCollection AddCertificatePdfRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        var permitLimit = Math.Max(1, configuration.GetValue("RateLimiting:CertificatePdfPerMinute", 5));
        services.Configure<RateLimiterOptions>(options => options.AddPolicy(CertificatePdfPolicy, httpContext =>
            RateLimitPartition.GetFixedWindowLimiter(
                $"certificate-pdf:{SecuritySanitizer.GetRateLimitPartition(httpContext)}",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = permitLimit,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                    AutoReplenishment = true
                })));
        return services;
    }

    /// <summary>The coupon budget's name in the rate-limit log (the checkout preview and the payment share it).</summary>
    public const string CouponPreviewPolicy = "coupon-preview";

    /// <summary>
    /// The checkout page says whether a typed code is valid, and paying with a code says it too (a refused code fails the
    /// payment), so without a limit an account could test codes at the global ceiling (600 a minute). Both draw on one
    /// budget per account (<see cref="CouponAttemptLimiter"/> through <see cref="Filters.CouponAttemptLimitAttribute"/>):
    /// only requests that carry a couponCode count. The account budget is RateLimiting:CouponPreviewPerMinute (10 by
    /// default; the pages sit behind sign-in, so the network partition is only a fallback).
    /// A second budget per network, RateLimiting:CouponNetworkPerMinute (30), is shared by accounts opened from one network (SEC-20).
    /// Not a middleware policy: an endpoint takes one policy, and the payment keeps "forms".
    /// </summary>
    public static IServiceCollection AddCouponPreviewRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        var permitLimit = Math.Max(1, configuration.GetValue("RateLimiting:CouponPreviewPerMinute", 10));
        var networkPermitLimit = Math.Max(1, configuration.GetValue("RateLimiting:CouponNetworkPerMinute", 30));
        services.AddSingleton(new CouponAttemptLimiter(permitLimit, networkPermitLimit));
        return services;
    }

    /// <summary>
    /// A search request: the key q or s is present (even empty or spaces, by the same rule as the cache <see cref="PublicOutputCache.IsSearch"/>,
    /// so everything that bypasses the cache is counted here), or an endpoint that carries <see cref="CountsEveryRequestAsSearchAttribute"/>.
    /// Scope: read only on endpoints that carry the <see cref="SearchPolicy"/> policy (catalog, blog, live search);
    /// q on dashboard pages has nothing to do with it.
    /// </summary>
    public static bool IsSearchRequest(HttpContext httpContext)
        => PublicOutputCache.IsSearch(httpContext.Request.Query) ||
           httpContext.GetEndpoint()?.Metadata.GetMetadata<CountsEveryRequestAsSearchAttribute>() is not null;

    /// <summary>
    /// A ceiling on every request that reaches routing (static files are served before it), per signed-in user or per
    /// network for visitors: pages that are not cached (blog posts, signed-in course pages, the 404 path) had no limit of
    /// their own. RateLimiting:GlobalPerMinute (600; appsettings.Development.json raises it for Playwright). Health
    /// probes are left out so a busy load balancer never marks the server down.
    /// </summary>
    public static PartitionedRateLimiter<HttpContext> GlobalLimiter(int permitLimit)
        => PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
        {
            if (httpContext.Request.Path.StartsWithSegments("/health"))
                return RateLimitPartition.GetNoLimiter("global:health");
            var userId = httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier);
            var key = string.IsNullOrWhiteSpace(userId)
                ? $"global:ip:{SecuritySanitizer.GetRateLimitPartition(httpContext)}"
                : $"global:user:{userId}";
            return RateLimitPartition.GetSlidingWindowLimiter(key, _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = permitLimit,
                Window = TimeSpan.FromMinutes(1),
                SegmentsPerWindow = 6,
                QueueLimit = 0
            });
        });

    public static IServiceCollection AddRoleBasedRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        var globalPerMinute = Math.Max(1, configuration.GetValue("RateLimiting:GlobalPerMinute", 600));
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = (context, ct) => OnRejectedAsync(context, ct);
            options.GlobalLimiter = GlobalLimiter(globalPerMinute);

            // 1. The sensitive forms policy (sign-in, payment, sending questions)
            options.AddPolicy("forms", httpContext =>
            {
                // Admin and instructor manage content heavily (successive delete/reorder/edit), so their limit is higher than a student's or a visitor's
                var user = httpContext.User;
                var userId = user.FindFirstValue(ClaimTypes.NameIdentifier);
                var isStaff = user.IsInRole(AppRoles.Admin) || user.IsInRole(AppRoles.Instructor);
                var partitionKey = !string.IsNullOrWhiteSpace(userId)
                    ? $"form_user_{userId}"
                    : $"form_ip_{SecuritySanitizer.GetRateLimitPartition(httpContext)}";
                var permitLimit = isStaff ? 60 : !string.IsNullOrWhiteSpace(userId) ? 20 : 12;

                return RateLimitPartition.GetSlidingWindowLimiter(partitionKey, _ => new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = permitLimit,
                    Window = TimeSpan.FromMinutes(1),
                    SegmentsPerWindow = 4,
                    QueueLimit = 0
                });
            });

            // 2. A tiered policy by role (Admin/Instructor vs Student vs Anonymous IP)
            options.AddPolicy("segmented", httpContext =>
            {
                var user = httpContext.User;
                if (user.Identity?.IsAuthenticated == true)
                {
                    var userId = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? "auth";
                    var isStaff = user.IsInRole(AppRoles.Admin) || user.IsInRole(AppRoles.Instructor);

                    return RateLimitPartition.GetSlidingWindowLimiter($"role_{userId}", _ => new SlidingWindowRateLimiterOptions
                    {
                        PermitLimit = isStaff ? 300 : 120,
                        Window = TimeSpan.FromMinutes(1),
                        SegmentsPerWindow = 6,
                        QueueLimit = 2
                    });
                }

                var clientIp = SecuritySanitizer.GetRateLimitPartition(httpContext);
                return RateLimitPartition.GetSlidingWindowLimiter($"anon_{clientIp}", _ => new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = 30,
                    Window = TimeSpan.FromMinutes(1),
                    SegmentsPerWindow = 3,
                    QueueLimit = 0
                });
            });
        });

        return services;
    }

    /// <summary>
    /// Instead of an empty 429 page: a normal HTML form returns to the same page with a translated notice that includes the wait time,
    /// and fetch/JSON requests get 429 with Retry-After and a clear text.
    /// </summary>
    private static async ValueTask OnRejectedAsync(OnRejectedContext context, CancellationToken ct)
    {
        var http = context.HttpContext;
        var policy = http.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName ?? "global";
        var rejection = DescribeRejection(http, context.Lease, policy);

        if (rejection.IsBrowserFormPost)
        {
            var tempData = http.RequestServices.GetRequiredService<ITempDataDictionaryFactory>().GetTempData(http);
            MadarikControllerBase.SetNotice(tempData, rejection.Message, ToastKind.Warning);
            tempData.Save();

            http.Response.StatusCode = StatusCodes.Status303SeeOther;
            http.Response.Headers.Location = rejection.ReturnUrl;
            return;
        }

        http.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        http.Response.ContentType = "text/plain; charset=utf-8";
        await http.Response.WriteAsync(rejection.Message, ct);
    }

    /// <summary>What a refused request gets told, and where a browser form goes back to.</summary>
    internal sealed record Rejection(string Message, bool IsBrowserFormPost, string ReturnUrl);

    /// <summary>
    /// The part of a refusal every limiter shares (the middleware's policies and <see cref="Filters.CouponAttemptLimitAttribute"/>):
    /// sets Retry-After, logs which policy refused and for whom (account or network, never who), counts it, and builds the notice.
    /// </summary>
    internal static Rejection DescribeRejection(HttpContext http, RateLimitLease lease, string policy)
    {
        var seconds = MadarikControllerBase.SetRetryAfter(http.Response,
            lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter) ? retryAfter : TimeSpan.FromSeconds(60));

        var localizer = http.RequestServices.GetRequiredService<IStringLocalizer<SharedResource>>();
        var message = localizer["RateLimit_TooManyRequests", seconds].Value;

        var route = RouteTemplate.Of(http.GetEndpoint());
        http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Madarik.RateLimiting")
            .LogWarning("Rate limit rejected {Method} {Route}: policy {Policy}, partition {PartitionKind}, retry in {Seconds}s",
                LogValues.Method(http.Request), route, policy, http.User.Identity?.IsAuthenticated == true ? "account" : "network", seconds);

        var request = http.Request;
        var isBrowserFormPost = HttpMethods.IsPost(request.Method)
            && request.HasFormContentType
            && !string.Equals(request.Headers["X-Requested-With"], "XMLHttpRequest", StringComparison.OrdinalIgnoreCase);

        MadarikDiagnostics.RateLimitRejections.Add(1,
            new System.Collections.Generic.KeyValuePair<string, object?>("kind", isBrowserFormPost ? "form" : "api"));

        return new Rejection(message, isBrowserFormPost, LocalUrl.Encode(SafeReferer.LocalPathOrNull(request) ?? "/"));
    }

}
