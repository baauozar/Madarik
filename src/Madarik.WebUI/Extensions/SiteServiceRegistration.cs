using System.IO.Compression;
using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Domain.Constants;
using Madarik.Infrastructure.Caching;
using Madarik.Infrastructure.HumanCheck;
using Madarik.Infrastructure.Persistence;
using Madarik.Infrastructure.Realtime;
using Madarik.WebUI.Filters;
using Madarik.WebUI.Helpers;
using Madarik.WebUI.Middlewares;
using Madarik.WebUI.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Madarik.WebUI.Extensions;

/// <summary>The service groups Program.cs registers, one method per concern, in the order Program.cs calls them.</summary>
public static class SiteServiceRegistration
{
    /// <summary>Request timeout policy for exports and PDFs: past it the request is cancelled (504) instead of holding a thread.</summary>
    public const string SlowRequestPolicy = "slow";

    /// <summary>Options bound from configuration and validated at startup (a wrong value stops the start, not a request).</summary>
    public static WebApplicationBuilder AddValidatedSiteOptions(this WebApplicationBuilder builder)
    {
        builder.Services
            .AddOptions<AppOptions>()
            .BindConfiguration(AppOptions.SectionName)
            .ValidateDataAnnotations()
            // Canonical links, sitemap, email links and certificate URLs come from it: outside Development it must be the real site.
            .Validate(o => builder.Environment.IsDevelopment() || AppOptions.IsPublicHttpsUrl(o.PublicBaseUrl),
                "App:PublicBaseUrl must be the absolute https address of the public site (not localhost or a loopback IP) outside Development, e.g. App__PublicBaseUrl=https://madarik.example.")
            .ValidateOnStart();

        builder.Services
            .AddOptions<ClassroomOptions>()
            .BindConfiguration(ClassroomOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        builder.Services
            .AddOptions<RegistrationOptions>()
            .BindConfiguration(RegistrationOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        builder.Services
            .AddOptions<PaymentOptions>()
            .BindConfiguration(PaymentOptions.SectionName)
            .ValidateDataAnnotations()
            .Validate(o => string.Equals(o.Mode, "Demo", StringComparison.Ordinal), "Payments:Mode must be explicitly set to 'Demo'.")
            .ValidateOnStart();

        // The composer refuses reserved test domains (.test, .invalid, example.*) on a live deployment. Set in code from the
        // built host, never bound from configuration, so no setting can lift it on a server.
        builder.Services
            .AddOptions<OfficialMailOptions>()
            .PostConfigure<IHostEnvironment, IConfiguration>((o, environment, configuration) =>
                o.AllowReservedRecipientDomains = !environment.IsLiveDeployment(configuration));

        // The human check: a live deployment never runs without it by accident, so missing keys stop
        // the start unless Enabled=false is set on purpose. The test host leaves it off unless a test turns it on.
        // Read from the built host's environment and configuration (the test host's settings arrive after this call).
        builder.Services
            .AddOptions<TurnstileOptions>()
            .PostConfigure<IHostEnvironment, IConfiguration>((o, environment, configuration) =>
            {
                if (environment.IsTestHost(configuration))
                    o.Enabled ??= false;
            })
            .Validate<IHostEnvironment, IConfiguration>(
                (o, environment, configuration) => !environment.IsLiveDeployment(configuration) || o.Enabled == false || o.HasKeys,
                "Security:Turnstile:SiteKey and Security:Turnstile:SecretKey are required outside Development (Security__Turnstile__SiteKey, " +
                "Security__Turnstile__SecretKey as secrets). Set Security:Turnstile:Enabled=false only to run without the human check on purpose.")
            // Cloudflare's published test keys pass (or block) every visitor: fine in Development and the test host, never
            // on a server, where a test secret would turn the check into a formality.
            .Validate<IHostEnvironment, IConfiguration>(
                (o, environment, configuration) => !environment.IsLiveDeployment(configuration) || o.Enabled == false || !o.UsesAnyTestKey,
                "Security:Turnstile:SiteKey or Security:Turnstile:SecretKey is one of Cloudflare's test keys, which a live deployment refuses. " +
                "Set the keys of the site's own Turnstile widget.")
            .ValidateOnStart();

        return builder;
    }

    /// <summary>The human check's request-side services: the form check with its outage policy, and the sign-in threshold.</summary>
    public static IServiceCollection AddHumanCheck(this IServiceCollection services)
    {
        services.AddScoped<HumanCheckGate>();
        services.AddScoped<SignInHumanCheck>();
        return services;
    }

    public static IServiceCollection AddSiteSignalR(this IServiceCollection services)
    {
        services.AddSignalR(options =>
        {
            Microsoft.AspNetCore.SignalR.HubOptionsExtensions.AddFilter<RevokedUserHubFilter>(options); // sessions cut off (lock, delete, role removal): no hub calls
            Microsoft.AspNetCore.SignalR.HubOptionsExtensions.AddFilter<StaffTwoFactorHubFilter>(options); // staff 2FA on each hub call (the connection itself: HubAccess policy)
            options.MaximumReceiveMessageSize = 4 * 1024;
            options.ClientTimeoutInterval = TimeSpan.FromSeconds(45);
            options.KeepAliveInterval = TimeSpan.FromSeconds(15);
            options.EnableDetailedErrors = false;
        });
        return services;
    }

    public static IServiceCollection AddSiteErrorHandling(this IServiceCollection services)
    {
        services.AddProblemDetails();
        services.AddExceptionHandler<GlobalExceptionHandler>();
        // Development has no UseExceptionHandler: ExpectedExceptionsInDevelopmentMiddleware calls the handler directly.
        services.AddSingleton<GlobalExceptionHandler>();
        return services;
    }

    /// <summary>Controllers with every global filter in one place, antiforgery, lowercase URLs and quiet TempData cookies.</summary>
    public static IServiceCollection AddSiteMvc(this IServiceCollection services)
    {
        services.AddControllersWithViews(o =>
        {
            o.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
            o.Filters.Add<ValidationExceptionFilter>();
            o.Filters.Add<GracefulAntiforgeryExceptionFilter>();
            o.Filters.AddService<RequireStaffTwoFactorFilter>();
            // An action filter: runs only once authorization and antiforgery validation have passed.
            o.Filters.Add<QueryCultureCookieFilter>();
            o.Filters.Add<RedirectsKeepTheQueryCultureFilter>();
            o.Filters.Add<RedirectUrlsAreAsciiFilter>();
            o.Filters.Add<RefusedFormStatusFilter>();
        }).AddViewLocalization().AddSharedResourceValidationMessages();

        // TempData without "Set-Cookie: delete" for a visitor who has no cookie, otherwise OutputCache stores no public page
        services.AddQuietTempDataCookies();

        // The header name matches main.js (RequestVerificationToken)
        services.AddAntiforgery(o =>
        {
            o.HeaderName = "RequestVerificationToken";
            o.Cookie.Name = "Madarik.Antiforgery";
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = SameSiteMode.Lax;
            o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        });

        services.Configure<Microsoft.AspNetCore.Routing.RouteOptions>(o => o.LowercaseUrls = true);
        return services;
    }

    /// <summary>
    /// Deny by default: an endpoint without [Authorize]/[AllowAnonymous] requires a signed-in user, so a new controller
    /// can never be public by accident. Public controllers opt out with [AllowAnonymous]. Hub requests get bare 401/403
    /// instead of a redirect to the login or error page.
    /// </summary>
    public static IServiceCollection AddSiteAuthorization(this IServiceCollection services)
    {
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(AppPolicies.AdminOnly, p => p.RequireRole(AppRoles.Admin))
            .AddPolicy(AppPolicies.InstructorOnly, p => p.RequireRole(AppRoles.Instructor, AppRoles.Admin))
            .AddPolicy(AppPolicies.StudentOnly, p => p.RequireRole(AppRoles.Student, AppRoles.Admin))
            .AddPolicy(AppPolicies.HubAccess, p => p.RequireAuthenticatedUser().AddRequirements(new HubAccessRequirement()));
        services.AddScoped<StaffTwoFactorGate>();
        services.AddScoped<Microsoft.AspNetCore.Authorization.IAuthorizationHandler, HubAccessHandler>();

        services.AddBareHubAuthenticationResponses();
        return services;
    }

    public static IServiceCollection AddSiteResponseCompression(this IServiceCollection services)
    {
        services.AddResponseCompression(o =>
        {
            o.EnableForHttps = true;
            o.Providers.Add<BrotliCompressionProvider>();
            o.Providers.Add<GzipCompressionProvider>();
            // The icon sprite and the web manifest are text too; the default list leaves them out.
            o.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(["image/svg+xml", "application/manifest+json"]);
        });
        // Optimal, not Fastest: Fastest sent the 154 KB stylesheet as 47 KB, and on a slow phone link those bytes share the
        // first second with the hero photo (the LCP). Optimal stays a fast level for per-request compression.
        services.Configure<BrotliCompressionProviderOptions>(o => o.Level = CompressionLevel.Optimal);
        return services;
    }

    /// <summary>The session radar, email link base and Identity errors in the request language.</summary>
    public static IServiceCollection AddAccountSessionServices(this IServiceCollection services)
    {
        // Session radar (singleton, once)
        // Redis (ConnectionStrings:Redis) registers its shared tracker earlier in AddCloudScaleReadiness; TryAdd keeps it.
        services.TryAddSingleton<IActiveUserSessionTracker, InMemoryActiveUserSessionTracker>();
        services.AddSingleton<EmailLinkBaseUrl>();
        // Identity errors (password, duplicate email...) in the request language instead of fixed English
        services.AddScoped<Microsoft.AspNetCore.Identity.IdentityErrorDescriber, LocalizedIdentityErrorDescriber>();
        return services;
    }

    /// <summary>
    /// OutputCache: public pages are stored for visitors only, split by language (no signed-in HTML leaks), canonical
    /// query only. The registered store is wrapped so HybridCache is cleared under the same tag
    /// (<see cref="HybridAwareOutputCacheStore"/>). Application commands that change public pages
    /// (IInvalidatesPublicCache) clear the cache through <see cref="IPublicCacheInvalidator"/>, never controllers.
    /// </summary>
    public static IServiceCollection AddPublicOutputCacheWithHybridEviction(this IServiceCollection services)
    {
        services.AddPublicOutputCache();

        var innerStore = services.Last(d => d.ServiceType == typeof(IOutputCacheStore));
        services.Remove(innerStore);
        services.AddSingleton<IOutputCacheStore>(sp =>
        {
            var inner = (IOutputCacheStore)(
                innerStore.ImplementationInstance
                ?? innerStore.ImplementationFactory?.Invoke(sp)
                ?? ActivatorUtilities.CreateInstance(sp, innerStore.ImplementationType!));
            return new HybridAwareOutputCacheStore(
                inner, sp.GetRequiredService<HybridCache>(),
                sp.GetRequiredService<ICacheTagBroadcaster>(),
                sp.GetRequiredService<TimeProvider>(),
                sp.GetRequiredService<ILogger<HybridAwareOutputCacheStore>>());
        });

        services.AddSingleton<IPublicCacheInvalidator, OutputCachePublicInvalidator>();
        // The parsed article body for signed-in readers (the public tag above also clears it).
        services.AddSingleton<ArticleOutlineCache>();
        return services;
    }

    public static IServiceCollection AddSiteHealthChecks(this IServiceCollection services)
    {
        services.AddHealthChecks()
            .AddDbContextCheck<AppDbContext>("db")
            .AddCheck<PendingMigrationsHealthCheck>("migrations")
            .AddCheck<OutboxBacklogHealthCheck>("outbox", failureStatus: HealthStatus.Degraded)
            .AddCheck<HumanCheckHealthCheck>("human-check", failureStatus: HealthStatus.Degraded);
        return services;
    }

    /// <summary>
    /// Endpoints marked [RequestTimeout("slow")] (CSV exports, the admin snapshot, certificate PDFs) are cancelled after 30
    /// seconds: a slow export can no longer hold a server thread and a database connection for minutes. Others have none.
    /// </summary>
    public static IServiceCollection AddSiteRequestTimeouts(this IServiceCollection services)
        => services.AddRequestTimeouts(o => o.AddPolicy(SlowRequestPolicy, TimeSpan.FromSeconds(30)));
}
