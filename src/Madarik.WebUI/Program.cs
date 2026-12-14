global using Madarik.Application.Features.Classroom.DTOs;
global using Madarik.Application.Features.Dashboards.DTOs;
using Madarik.Application;
using Madarik.Infrastructure;
using Madarik.Infrastructure.Seeding;
using Madarik.WebUI;
using Madarik.WebUI.Extensions;
using Madarik.WebUI.Helpers;
using Madarik.WebUI.Middlewares;
using Madarik.WebUI.Services;
using Serilog;
using Serilog.Formatting.Compact;

if (args.Contains(ContainerHealthCheck.Flag))
    return await ContainerHealthCheck.RunAsync();

var builder = WebApplication.CreateBuilder(args);

// ═══════════════════════════════════════════════════════════════════
// 1) SERVICES — all registrations go here, only before builder.Build() (the groups are in Extensions/SiteServiceRegistration.cs)
// ═══════════════════════════════════════════════════════════════════

// Kestrel limits + FormOptions + DataProtection + CookiePolicy + the sign-in cookie name (one source for the limits)
builder.AddServerHardening();
builder.AddMadarikTelemetry();

// Serilog structured JSON logging. ReadFrom.Services: sinks registered in DI, which only the tests add.
// preserveStaticLogger: each host owns its logger (nothing uses the static Log); otherwise parallel test hosts share
// the last one built, and disposing any host silences them all.
// So the static Serilog.Log stays silent: write logs through ILogger<T> (SourceNeverWritesToTheStaticSerilogLogTests).
builder.Host.UseSerilog((ctx, services, lc) => lc
    .ReadFrom.Configuration(ctx.Configuration)
    .ReadFrom.Services(services)
    .Enrich.FromLogContext()
    .Enrich.With<CertificatePathLogEnricher>()   // after the scope properties: no certificate code in RequestPath
    .WriteTo.Console(new RenderedCompactJsonFormatter()), preserveStaticLogger: true);

builder.AddValidatedSiteOptions();
var trustedProxies = builder.AddTrustedProxies();

builder.Services.AddHttpContextAccessor();

// Application & Infrastructure (ICurrentUser is registered inside Infrastructure; do not register it here a second time)
builder.Services.AddApplicationServices();
builder.Services.AddInfrastructureServices(builder.Configuration);
builder.Services.AddMediator(options => options.ServiceLifetime = ServiceLifetime.Scoped);   // source generator

builder.Services.AddSiteSignalR();
builder.Services.AddSiteErrorHandling();
builder.Services.AddLocalization(o => o.ResourcesPath = "Resources");

// RequireStaffTwoFactorFilter + Redis scale-out; must run before the output cache is added
builder.Services.AddCloudScaleReadiness(builder.Configuration);

builder.Services.AddSiteMvc();
builder.Services.AddSiteAuthorization();
builder.Services.AddSiteRateLimiting(builder.Configuration);
builder.Services.AddSiteRequestTimeouts();
builder.Services.AddSiteResponseCompression();
builder.Services.AddAccountSessionServices();
builder.Services.AddHumanCheck();
builder.Services.AddPublicOutputCacheWithHybridEviction();

builder.Services.AddHsts(o =>
{
    o.MaxAge = TimeSpan.FromDays(365);
    o.IncludeSubDomains = true;
});

builder.Services.AddSiteHealthChecks();

// ═══════════════════════════════════════════════════════════════════
// 2) BUILD — after this line no builder.Services.* call is allowed
// ═══════════════════════════════════════════════════════════════════
var app = builder.Build();

// Validation messages and field names in the UI language (Val_* / Field_* in SharedResource)
ValidationLocalization.Configure(
    app.Services.GetRequiredService<Microsoft.Extensions.Localization.IStringLocalizer<SharedResource>>());

// Trusted proxies and the attachment signing key: a live deployment refuses to start without them.
app.EnsureRequiredSettings(trustedProxies);

// Outside Development: refuse to start when a Data Protection key row cannot be decrypted (a PFX missing from
// DataProtection:PreviousCertificates after a rotation), before anything reads or writes protected data.
await app.EnsureDataProtectionKeysReadableAsync();

// Seeding (Migrate runs in Development only, inside IdentitySeeder)
await IdentitySeeder.SeedAllAsync(app.Services);

// ═══════════════════════════════════════════════════════════════════
// 3) PIPELINE — one fixed order only
// ═══════════════════════════════════════════════════════════════════
app.UseForwardedHeaders();

// GET/HEAD with a body → 400 before anything reads the request (MVC binds form fields on GET; the cache key does not see them).
app.UseMiddleware<BodylessReadRequestMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.UseDeveloperExceptionPage();
    // Not found / validation / business rule keep their Production status codes; only real failures reach the page above.
    app.UseMiddleware<ExpectedExceptionsInDevelopmentMiddleware>();
}
else
{
    app.UseExceptionHandler(new ExceptionHandlerOptions
    {
        ExceptionHandlingPath = "/error",
        // GlobalExceptionHandler has already logged the failure with its correlation id. The middleware's own second
        // entry is silenced in logging (Serilog override for ExceptionHandlerMiddleware), not with
        // SuppressDiagnosticsCallback, which would also drop the exception type (error.type) from
        // http.server.request.duration and the diagnostic event. Answers a handler completed (400/404/409) are already
        // suppressed by default.
    });
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/error/{0}");
// Hub requests keep their bare status code (no re-executed error page).
app.UseMiddleware<HubStatusCodesMiddleware>();
app.UseHttpsRedirection();

// Security headers + a CSP nonce for every request
app.UseMiddleware<SecurityHeadersMiddleware>();

app.UseResponseCompression();

// immutable only for ?v= content hashes and hashed esbuild chunks; everything else one day (StaticFileCaching).
app.UseStaticFiles(new StaticFileOptions { OnPrepareResponse = StaticFileCaching.Apply });
app.UseUploadedFiles();

// HEAD → GET without a body, after the static files (they answer HEAD themselves) and before routing and the output cache
// ([HttpGet] actions never matched HEAD: 404). Which endpoints answer it is decided after routing (HeadOnlyOnReadOnlyPagesMiddleware).
app.UseMiddleware<HeadAsGetMiddleware>();

app.UseSiteLocalization();

// Hub WebSocket upgrades only from App:PublicBaseUrl's origin (CORS does not cover the upgrade).
app.UseSiteWebSockets();

app.UseRouting();

// [RequestTimeout("slow")] endpoints (exports, PDFs) are cancelled after 30 seconds; needs the endpoint, so after routing.
app.UseRequestTimeouts();

// HEAD only on output-cached pages and [ServesHead] endpoints; other GETs (some change state) answer 405 without running.
app.UseMiddleware<HeadOnlyOnReadOnlyPagesMiddleware>();

// Output-cached pages: /COURSES → 301 /courses before the cache (its key ignores case, so one casing would fill it for all).
app.UseMiddleware<LowercaseCachedPathMiddleware>();

app.UseCookiePolicy();
app.UseAuthentication();
// After authentication: end sessions that started before the cutoff (lock, delete, role removal). Before authorization: an ended session
// gets its 401 (hubs) or sign-out (pages) before any policy runs, so a revoked staff account without 2FA is told its
// session ended (401) instead of the HubAccess 403.
app.UseMiddleware<ActiveSessionTrackingMiddleware>();
// After authentication: the forms/segmented policies partition by user and role; before this, everyone counted as an "anonymous visitor" limited by IP address.
app.UseRateLimiter();
app.UseAuthorization();

app.UseOutputCache();

app.MapSiteEndpoints();

await app.RunAsync();
return 0;

// WebApplicationFactory<Program> in the integration tests
public partial class Program;
