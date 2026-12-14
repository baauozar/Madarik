using System.Security.Cryptography.X509Certificates;
using Madarik.Infrastructure.Caching;
using Madarik.Infrastructure.Persistence;
using Madarik.WebUI.Filters;
using Madarik.WebUI.Helpers;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.Features;

namespace Madarik.WebUI.Extensions;

public static class ProductionHardeningExtensions
{
    // 6 MB: covers lesson attachments (SecureFileStorageService = 5 MB) + the form fields
    private const long MaxRequestBodyBytes = 6 * 1024 * 1024;

    /// <summary>The sign-in cookie of a live deployment (Development and the test host keep "Madarik.Identity.Session").</summary>
    public const string HostOnlySessionCookieName = "__Host-Madarik.Session";
    public const string HostOnlyAntiforgeryCookieName = "__Host-Madarik.Antiforgery";
    public const string HostOnlyTempDataCookieName = "__Host-Madarik.TempData";

    public static WebApplicationBuilder AddServerHardening(this WebApplicationBuilder builder)
    {
        // 1. Protect Kestrel from memory-exhaustion attacks with huge files (large payload DoS protection)
        builder.WebHost.ConfigureKestrel(serverOptions =>
        {
            serverOptions.AddServerHeader = false; // Hide the "Server: Kestrel" fingerprint from attackers
            serverOptions.Limits.MaxRequestBodySize = MaxRequestBodyBytes;
            serverOptions.Limits.KeepAliveTimeout = TimeSpan.FromMinutes(2);
            serverOptions.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(20);
        });

        // 2. Limit the size of Multipart/Form-Data forms
        builder.Services.Configure<FormOptions>(options =>
        {
            options.MultipartBodyLengthLimit = MaxRequestBodyBytes;
            options.ValueLengthLimit = 64 * 1024; // 64 KB max per text input field
            options.ValueCountLimit = 256; // Prevent hash-collision attacks through thousands of fields
        });

        // 3. Data Protection keys in the database: they used to be on the container disk, so they were lost on every deploy (all sessions, antiforgery tokens
        //    and two-factor checks became invalid), could not be shared between several instances, and a non-root container cannot create the folder at all.
        //    Encryption at rest: a PFX certificate through DataProtection:CertificatePath (+ CertificatePassword) in production,
        //    and the previous certificates after a rotation in DataProtection:PreviousCertificates (decrypt only).
        var dataProtection = builder.Services.AddDataProtection()
            // Never rename: the application name isolates the key ring, so a new name would orphan every protected value.
            .SetApplicationName("Madarik.Enterprise.LMS")
            .PersistKeysToDbContext<AppDbContext>()
            .SetDefaultKeyLifetime(TimeSpan.FromDays(90));

        // Rotation: the current PFX encrypts new keys; older PFX files listed in PreviousCertificates only decrypt the
        // key rows they once encrypted (keys are never re-encrypted, and data protected under them must stay readable).
        var decryptionCertificates = new List<X509Certificate2>();
        var certificatePath = builder.Configuration["DataProtection:CertificatePath"];
        if (!string.IsNullOrWhiteSpace(certificatePath))
        {
            var certificate = X509CertificateLoader.LoadPkcs12FromFile(
                certificatePath, builder.Configuration["DataProtection:CertificatePassword"]);
            dataProtection.ProtectKeysWithCertificate(certificate);
            decryptionCertificates.Add(certificate);
            builder.Services.AddSingleton(new DataProtectionCurrentCertificate(certificate.Thumbprint));
        }

        foreach (var previous in builder.Configuration.GetSection("DataProtection:PreviousCertificates").GetChildren())
        {
            var previousPath = previous["Path"];
            if (string.IsNullOrWhiteSpace(previousPath))
                throw new InvalidOperationException(
                    $"DataProtection:PreviousCertificates:{previous.Key}:Path is empty. Each entry needs the path of an old PFX.");
            decryptionCertificates.Add(X509CertificateLoader.LoadPkcs12FromFile(previousPath, previous["Password"]));
        }

        if (decryptionCertificates.Count > 0)
            dataProtection.UnprotectKeysWithAnyCertificate([.. decryptionCertificates]);

        if (string.IsNullOrWhiteSpace(certificatePath) && builder.Environment.IsLiveDeployment(builder.Configuration) &&
            !builder.Configuration.GetValue<bool>("DataProtection:AllowUnprotectedKeys"))
        {
            // The keys are in the same database: without a certificate, anyone who steals a copy of the database can decrypt everything encrypted with them (2FA secrets, phone numbers,
            // contact messages, the archive) and forge sign-in cookies. The refusal is explicit instead of silently deploying something that protects nothing.
            throw new InvalidOperationException(
                "Outside Development, the site needs DataProtection:CertificatePath (PFX that encrypts the Data Protection keys). " +
                "Set DataProtection:AllowUnprotectedKeys=true only for a throwaway environment.");
        }

        // 4. Support safe operation behind a reverse proxy (Nginx / Cloudflare / Docker)
        // ForwardedHeaders is configured once in Program.cs (with App:TrustedProxies)

        // 5. Harden every cookie the platform sends
        // Outside Development: all cookies are always Secure (they do not depend on the request arriving over HTTPS, so a proxy misconfiguration does not send them in clear text).
        var secure = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        builder.Services.Configure<CookiePolicyOptions>(options =>
        {
            options.HttpOnly = Microsoft.AspNetCore.CookiePolicy.HttpOnlyPolicy.Always;
            options.Secure = secure;
            options.MinimumSameSitePolicy = SameSiteMode.Lax;
        });
        builder.Services.PostConfigureAll<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>(
            o => o.Cookie.SecurePolicy = secure);   // Sign-in, the 2FA step, and "remember this device"

        var liveDeployment = builder.Environment.IsLiveDeployment(builder.Configuration);

        // The language cookie's name is chosen once here; the switch, the form filter and the language provider read this instance.
        builder.Services.AddSingleton(new CultureCookie(liveDeployment));
        // The known-device cookie follows the same rule: __Host- on a live deployment, a plain name on plain http.
        builder.Services.AddSingleton(sp => new KnownDeviceCookie(liveDeployment,
            sp.GetRequiredService<IDataProtectionProvider>(), sp.GetRequiredService<TimeProvider>()));

        // A live deployment names the sign-in cookie with the __Host- prefix: the browser then accepts it only when Secure,
        // with Path=/ and no Domain, so a sibling subdomain or a plain-http page cannot plant or overwrite a session cookie.
        // Development and the test host (plain http) keep the old name.
        if (liveDeployment)
        {
            builder.Services.PostConfigure<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>(
                Microsoft.AspNetCore.Identity.IdentityConstants.ApplicationScheme, o =>
                {
                    o.Cookie.Name = HostOnlySessionCookieName;
                    o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                    o.Cookie.Path = "/";
                    o.Cookie.Domain = null;
                });

            // The antiforgery cookie too: a sibling subdomain could otherwise plant a known token pair (cookie tossing) and
            // forge posts. Always is safe here because a live deployment cannot start without its trusted proxies, so HTTPS is
            // seen; a proxy that drops X-Forwarded-Proto already breaks the __Host- sign-in cookie the same way.
            builder.Services.PostConfigure<Microsoft.AspNetCore.Antiforgery.AntiforgeryOptions>(o =>
            {
                o.Cookie.Name = HostOnlyAntiforgeryCookieName;
                o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                o.Cookie.Path = "/";
                o.Cookie.Domain = null;
            });

            // And the TempData cookie (notices after a redirect): a planted one could show a forged notice. The quiet
            // provider reads the same options, so it still skips the delete for a visitor without the cookie.
            builder.Services.PostConfigure<Microsoft.AspNetCore.Mvc.CookieTempDataProviderOptions>(o =>
            {
                o.Cookie.Name = HostOnlyTempDataCookieName;
                o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                o.Cookie.Path = "/";
                o.Cookie.Domain = null;
            });
        }

        return builder;
    }
    /// <summary>
    /// ConnectionStrings:Redis set: everything that must agree across servers moves to Redis (distributed cache and
    /// HybridCache L2, session radar and instant kicks, lounge membership, SignalR backplane, output cache, cache-tag
    /// eviction on every server). Not set: all of it stays in this process, which is correct for a single server.
    /// Must run before AddOutputCache (the HybridAwareOutputCacheStore wraps whichever store is registered).
    /// </summary>
    public static IServiceCollection AddCloudScaleReadiness(
        this IServiceCollection services,
        Microsoft.Extensions.Configuration.IConfiguration configuration)
    {
        var redisConnection = configuration.GetConnectionString("Redis");

        if (!string.IsNullOrWhiteSpace(redisConnection))
        {
            var connection = RedisScaleOut.CreateConnection(redisConnection);
            services.AddRedisSharedState(connection);
            // Channel names get the "madarik:" prefix from the shared connection (ConfigurationOptions.ChannelPrefix).
            services.AddSignalR().AddStackExchangeRedis(o => o.ConnectionFactory = _ => Task.FromResult(connection.Value));
            services.AddStackExchangeRedisOutputCache(o =>
            {
                o.InstanceName = RedisScaleOut.InstanceName + "output:";
                o.ConnectionMultiplexerFactory = () => Task.FromResult(connection.Value);
            });
        }

        services.AddScoped<RequireStaffTwoFactorFilter>();
        return services;
    }
}
