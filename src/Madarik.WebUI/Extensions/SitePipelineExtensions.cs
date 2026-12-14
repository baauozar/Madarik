using System.Globalization;
using Madarik.Domain.Constants;
using Madarik.Infrastructure.Email;
using Madarik.Infrastructure.Hubs;
using Madarik.Infrastructure.Realtime;
using Madarik.Infrastructure.Security;
using Madarik.WebUI.Helpers;
using Madarik.WebUI.Middlewares;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Localization;

namespace Madarik.WebUI.Extensions;

/// <summary>Startup checks and the pipeline pieces Program.cs calls by name; the middleware order itself stays in Program.cs.</summary>
public static class SitePipelineExtensions
{
    /// <summary>Settings without which a live deployment must not start (a warning in a log is easy to miss).</summary>
    public static void EnsureRequiredSettings(this WebApplication app, string[] trustedProxies)
    {
        // Behind a reverse proxy (Docker/nginx/Cloudflare) without TrustedProxies: every request looks like it comes from the proxy address, so the sign-in limit
        // (5 per minute) becomes one bucket for all users (a single attacker locks sign-in for everyone), and Request.IsHttps = false,
        // so there is no HSTS and no Secure cookies. So startup is blocked (not just a log warning) unless it is declared that there is no proxy.
        if (app.Environment.IsLiveDeployment(app.Configuration) && trustedProxies.Length == 0 &&
            !app.Configuration.GetValue<bool>("App:NoReverseProxy"))
        {
            throw new InvalidOperationException(
                "App:TrustedProxies is empty outside Development. List the reverse proxy IP/CIDR (e.g. App__TrustedProxies__0=172.18.0.0/16), " +
                "or set App:NoReverseProxy=true if Kestrel is exposed directly.");
        }

        // Canonical, sitemap, email and certificate links all name App:PublicBaseUrl: when host filtering refuses that host,
        // every one of those links answers 400 while the site itself looks healthy on another name.
        var publicBaseUrl = app.Configuration["App:PublicBaseUrl"];
        if (app.Environment.IsLiveDeployment(app.Configuration) &&
            !PublicHostIsAllowed(publicBaseUrl, app.Configuration["AllowedHosts"]))
        {
            throw new InvalidOperationException(
                $"App:PublicBaseUrl ({publicBaseUrl}) names a host that AllowedHosts ({app.Configuration["AllowedHosts"]}) refuses. " +
                "Add the host to AllowedHosts (e.g. AllowedHosts=madarik.example;www.madarik.example), or fix App:PublicBaseUrl.");
        }

        // No built-in AllowedHosts and no built-in sender: a deployment names its own domain, never a default from the repository.
        if (app.Environment.IsLiveDeployment(app.Configuration))
        {
            if (string.IsNullOrWhiteSpace(app.Configuration["AllowedHosts"]))
                throw new InvalidOperationException(
                    "AllowedHosts is empty outside Development. Set it to your domain (e.g. AllowedHosts=madarik.example;www.madarik.example).");

            // "*" turns host filtering off: host-header attacks (poisoned links, cache keys) would get through.
            if (app.Configuration["AllowedHosts"]!.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Contains("*"))
                throw new InvalidOperationException(
                    "AllowedHosts contains \"*\" outside Development, which accepts any Host header. Name your domain instead (e.g. AllowedHosts=madarik.example;www.madarik.example).");

            var connectionProblem = DatabaseConnectionProblem(
                app.Configuration.GetConnectionString("DefaultConnection"),
                app.Configuration.GetValue<bool>(AllowUntrustedServerCertificateKey));
            if (connectionProblem is not null)
                throw new InvalidOperationException(connectionProblem);

            var missingMail = MissingMailSettings(app.Configuration);
            if (missingMail.Count > 0)
                throw new InvalidOperationException(
                    $"Outgoing mail is not configured outside Development: set {string.Join(", ", missingMail)} " +
                    "(Email__Smtp__User, Email__Smtp__Password and Email__Smtp__FromAddress; the sender must be on a domain authenticated in Brevo).");
        }

        // The attachment link signing key: outside Development startup is blocked; in Development it is a warning (only the attachment pages fail).
        if (!SignedResourceUrlHelper.HasValidSigningKey(app.Configuration))
        {
            if (!app.Environment.IsDevelopment())
                throw new InvalidOperationException(
                    "Security:AttachmentSigningKey is missing or shorter than 32 characters. Set it as a secret (Security__AttachmentSigningKey).");
            app.Logger.LogWarning("Security:AttachmentSigningKey is not set (32+ chars): attachment download links will fail. Set it with dotnet user-secrets.");
        }
    }

    /// <summary>Only the CI Production smoke test sets this (its SQL Server container has a self-signed certificate).</summary>
    public const string AllowUntrustedServerCertificateKey = "Database:AllowUntrustedServerCertificate";

    /// <summary>
    /// Why a live deployment's database connection string is refused, or null when it is fine: the link must be encrypted
    /// (Encrypt=True, Mandatory or Strict, spelled out) and must not skip certificate validation (TrustServerCertificate),
    /// which would let anyone on the network impersonate the database. A missing string is left to the later connection error.
    /// </summary>
    public static string? DatabaseConnectionProblem(string? connectionString, bool allowUntrustedServerCertificate)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
            return null;

        var builder = new System.Data.Common.DbConnectionStringBuilder();
        try
        {
            builder.ConnectionString = connectionString;
        }
        catch (ArgumentException)
        {
            return "ConnectionStrings:DefaultConnection cannot be read as a connection string.";
        }

        static bool IsTrue(object? value)
            => value?.ToString()?.Trim().ToLowerInvariant() is "true" or "yes" or "1";

        object? Get(params string[] names)
        {
            foreach (var name in names)
                if (builder.TryGetValue(name, out var value))
                    return value;
            return null;
        }

        if (!allowUntrustedServerCertificate && IsTrue(Get("TrustServerCertificate", "Trust Server Certificate")))
            return "ConnectionStrings:DefaultConnection has TrustServerCertificate=True, which a live deployment refuses: install the " +
                   "server's certificate chain on the host instead. (Database:AllowUntrustedServerCertificate=true is for the CI smoke test only.)";

        var encrypt = Get("Encrypt")?.ToString()?.Trim().ToLowerInvariant();
        if (encrypt is not ("true" or "yes" or "1" or "mandatory" or "strict"))
            return "ConnectionStrings:DefaultConnection must set Encrypt=True (or Mandatory/Strict) on a live deployment.";

        return null;
    }

    private static List<string> MissingMailSettings(IConfiguration configuration)
    {
        List<string> missing = [];
        foreach (var name in new[] { "User", "Password", "FromAddress" })
        {
            var key = $"{EmailOptions.SectionName}:{name}";
            if (string.IsNullOrWhiteSpace(configuration[key]))
                missing.Add(key);
        }
        return missing;
    }

    /// <summary>
    /// Whether host filtering (AllowedHosts, ';'-separated, "*" for any host, "*.example.com" for subdomains, ports ignored)
    /// lets the public base URL's host through. Empty AllowedHosts means no filtering. An unparsable URL is left to the
    /// AppOptions validation, which reports it more clearly.
    /// </summary>
    public static bool PublicHostIsAllowed(string? publicBaseUrl, string? allowedHosts)
    {
        if (!Uri.TryCreate(publicBaseUrl, UriKind.Absolute, out var uri))
            return true;
        var entries = (allowedHosts ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (entries.Length == 0)
            return true;

        var host = uri.IdnHost;
        foreach (var entry in entries)
        {
            if (entry == "*")
                return true;
            if (entry.StartsWith("*.", StringComparison.Ordinal)
                ? host.EndsWith(entry[1..], StringComparison.OrdinalIgnoreCase)
                : string.Equals(host, entry, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Uploaded files: in production a permanent folder that deploys do not wipe (Storage:UploadsPath): outside the site folder, or a Docker VOLUME.
    /// /uploads/... is cached for one day only (StaticFileCaching), not immutable.
    /// </summary>
    public static void UseUploadedFiles(this WebApplication app)
    {
        var uploadsRoot = UploadStorage.ResolveRoot(app.Configuration, app.Environment);
        if (app.Environment.IsLiveDeployment(app.Configuration) && string.IsNullOrWhiteSpace(app.Configuration[UploadStorage.ConfigKey]))
        {
            throw new InvalidOperationException(
                "Outside Development, the site needs Storage:UploadsPath: a folder outside the publish directory for uploaded images " +
                "(e.g. Storage__UploadsPath=/var/madarik/uploads). Include it in backups.");
        }
        if (app.Environment.IsLiveDeployment(app.Configuration) && UploadStorage.IsInsideWebRoot(uploadsRoot, app.Environment))
        {
            // Inside wwwroot the folder is replaced or wiped on every deploy, and users' files get mixed with the site's files.
            throw new InvalidOperationException(
                "Storage:UploadsPath must be outside the web root outside Development (e.g. /var/madarik/uploads).");
        }
        if (!UploadStorage.IsInsideWebRoot(uploadsRoot, app.Environment))
        {
            Directory.CreateDirectory(uploadsRoot);
            app.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(uploadsRoot),
                RequestPath = UploadStorage.RequestPath,
                OnPrepareResponse = StaticFileCaching.Apply
            });
        }
    }

    /// <summary>
    /// Arabic is the default language: a bare URL is the Arabic page and ?culture=en is the English one. Precedence: the
    /// ?culture= of the original request when a status page is re-executed, then ?culture= on the URL, then the language
    /// cookie, then Arabic. The browser's Accept-Language is not read: it is not part of the output-cache key, so it
    /// would store one visitor's language under a bare URL for everyone. Only ?culture= picks the language from the URL:
    /// the provider's second key (?ui-culture=) changed the page language without being part of the cache key. A form
    /// posted from a ?culture=en page keeps its language for the redirect after it: QueryCultureCookieFilter (MVC filter,
    /// after antiforgery validation).
    /// </summary>
    public static void UseSiteLocalization(this WebApplication app)
        => app.UseRequestLocalization(SiteLocalizationOptions(app.Services.GetRequiredService<CultureCookie>()));

    /// <summary>The language providers and their order (see <see cref="UseSiteLocalization"/>); the cookie name is the one the site writes (<see cref="CultureCookie"/>).</summary>
    public static RequestLocalizationOptions SiteLocalizationOptions(CultureCookie cultureCookie)
    {
        var supportedCultures = new[] { new CultureInfo(QueryCulture.Arabic), new CultureInfo(QueryCulture.English) };
        var localization = new RequestLocalizationOptions
        {
            DefaultRequestCulture = new RequestCulture(QueryCulture.Arabic),
            SupportedCultures = supportedCultures,
            SupportedUICultures = supportedCultures
        };
        localization.RequestCultureProviders.Remove(
            localization.RequestCultureProviders.OfType<AcceptLanguageHeaderRequestCultureProvider>().Single());
        foreach (var fromQuery in localization.RequestCultureProviders.OfType<QueryStringRequestCultureProvider>())
            fromQuery.UIQueryStringKey = QueryCulture.Key;
        foreach (var fromCookie in localization.RequestCultureProviders.OfType<CookieRequestCultureProvider>())
            fromCookie.CookieName = cultureCookie.Name;
        localization.RequestCultureProviders.Insert(0, new ReExecutedQueryCultureProvider());
        return localization;
    }

    /// <summary>
    /// WebSocket upgrades (the hubs) only from the site's own pages: CORS does not cover the upgrade, so a foreign page
    /// could open a hub socket with the visitor's cookie. A request without an Origin header (not a browser) is left to the hub's policy.
    /// </summary>
    public static void UseSiteWebSockets(this WebApplication app)
        => app.UseWebSockets(SiteWebSocketOptions(app.Configuration, app.Environment));

    /// <summary>
    /// The allowed origins: App:PublicBaseUrl, every concrete AllowedHosts name (the www alias) with the public address's
    /// scheme and port, and in Development also the addresses the site listens on (urls), so the http launch profile works
    /// too. Hosts are written as browsers send them in Origin: lower case, an international name in punycode.
    /// </summary>
    public static WebSocketOptions SiteWebSocketOptions(IConfiguration configuration, IHostEnvironment environment)
    {
        var addresses = new List<string?>();
        if (Uri.TryCreate(configuration["App:PublicBaseUrl"], UriKind.Absolute, out var publicBase))
        {
            addresses.Add(publicBase.OriginalString);
            addresses.AddRange(SplitList(configuration["AllowedHosts"])
                .Where(host => !host.Contains('*'))
                .Select(host => $"{publicBase.Scheme}://{host}:{publicBase.Port}"));
        }
        if (environment.IsDevelopment())
            addresses.AddRange(SplitList(configuration["urls"]));   // a wildcard (http://+:5000) is not a URI and adds nothing

        var options = new WebSocketOptions();
        foreach (var address in addresses)
        {
            if (Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
            {
                var host = uri.HostNameType == UriHostNameType.IPv6 ? uri.Host : uri.IdnHost;
                var origin = uri.IsDefaultPort ? $"{uri.Scheme}://{host}" : $"{uri.Scheme}://{host}:{uri.Port}";
                if (!options.AllowedOrigins.Contains(origin))
                    options.AllowedOrigins.Add(origin);
            }
        }
        // An empty list would mean "any origin": refuse every browser upgrade instead (the hubs fall back to long polling).
        if (options.AllowedOrigins.Count == 0)
            options.AllowedOrigins.Add("null-origin.invalid");
        return options;
    }

    private static string[] SplitList(string? value)
        => (value ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>Health checks, hubs, MVC routes and the 404 catch-all.</summary>
    public static void MapSiteEndpoints(this WebApplication app)
    {
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous().WithMetadata(new ServesHeadAttribute());
        // ready checks the database, migrations and Redis on every request: a limit for visitors so it does not become an amplification tool.
        app.MapHealthChecks("/health/ready").AllowAnonymous().RequireRateLimiting("segmented").WithMetadata(new ServesHeadAttribute());

        // A connection ends when its sign-in cookie expires; a session cut off by an admin is refused at negotiate (401) by
        // ActiveSessionTrackingMiddleware and on every call by RevokedUserHubFilter. Staff without 2FA (while enforced) get 403
        // at negotiate from the HubAccess policy.
        app.MapHub<CourseChatHub>("/hubs/coursechat", o => o.CloseOnAuthenticationExpiration = true)
            .RequireAuthorization(AppPolicies.HubAccess);
        app.MapHub<MadarikNotificationHub>("/hubs/notifications", o => o.CloseOnAuthenticationExpiration = true)
            .RequireAuthorization(AppPolicies.HubAccess);

        app.MapControllerRoute(
            name: "areas",
            pattern: "{area:exists}/{controller=Dashboard}/{action=Index}/{id?}");

        app.MapControllerRoute(
            name: "course-details",
            pattern: "courses/{slug}",
            defaults: new { controller = "Courses", action = "Details" });

        app.MapControllerRoute(
            name: "blog-details",
            pattern: "blog/{slug}",
            defaults: new { controller = "Blog", action = "Details" });

        app.MapControllerRoute(
            name: "default",
            pattern: "{controller=Home}/{action=Index}/{id?}");

        // Unknown URLs: without an endpoint the deny-by-default fallback policy would send visitors to the login page instead of a
        // 404. This anonymous catch-all answers 404 and UseStatusCodePagesWithReExecute renders the normal error page.
        app.MapFallback("{*path}", context =>
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return Task.CompletedTask;
        }).AllowAnonymous().WithMetadata(new ServesHeadAttribute());
    }
}
