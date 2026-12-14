using System.Collections.Concurrent;
using System.Net;
using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Certificates;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Extensions;
using Madarik.WebUI.Helpers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting.Internal;
using Serilog.Core;
using Serilog.Events;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// A certificate code names a person. The failure logs (exception handler, write-refusal filter, error page) wrote the
/// request path, so a failed /verify/{code}/pdf put the code in the log; they now write the route template, and
/// /verify requests are not traced (a span's url.path would carry the code).
/// </summary>
public sealed class CertificateCodesStayOutOfLogsTests(CertificateCodesStayOutOfLogsTests.Site site, CertificateCodesStayOutOfLogsTests.TraceSite traceSite)
    : IClassFixture<CertificateCodesStayOutOfLogsTests.Site>, IClassFixture<CertificateCodesStayOutOfLogsTests.TraceSite>
{
    private const string Code = "MDK-SECRET-PDF1";

    /// <summary>An operator lowers the broad Microsoft key to Trace: the appsettings.json pins must still hold.</summary>
    public sealed class TraceSite : Site
    {
        protected override string MicrosoftLevel => "Verbose";   // Serilog's name for Trace
        protected override string? PinnedLevel => null;
    }

    public class Site : TestSite
    {
        protected virtual string MicrosoftLevel => "Information";

        /// <summary>The level for the appsettings.json pins; null leaves them as appsettings.json sets them.</summary>
        protected virtual string? PinnedLevel => "Information";

        public ConcurrentQueue<LogEvent> Events { get; } = new();
        public FailingPdfs Pdfs { get; } = new();

        /// <summary>Each event as the JSON log would carry it: rendered message (@m), the whole exception (@x) and every property.</summary>
        public IEnumerable<string> Lines => Events.Select(e =>
            $"{e.RenderMessage()} {e.Exception} {string.Join(' ', e.Properties.Select(p => $"{p.Key}={p.Value}"))}");

        // An operator may lower the Microsoft levels to Information while debugging: the hosting "Request starting/finished"
        // and MVC events then carry the path, its query string and the route values.
        protected override void ConfigureSettings(IWebHostBuilder builder)
        {
            builder.UseSetting("Serilog:MinimumLevel:Override:Microsoft", MicrosoftLevel);
            builder.UseSetting("Serilog:MinimumLevel:Override:Microsoft.AspNetCore.Hosting", "Information");
            // appsettings.json pins Routing, HttpsPolicy and ControllerActionInvoker at Warning, which beats the broad key:
            // set them to PinnedLevel so their events are checked. Null (the Trace site) leaves the pins alone, since they
            // are what it checks.
            if (PinnedLevel is not null)
            {
                builder.UseSetting("Serilog:MinimumLevel:Override:Microsoft.AspNetCore.Routing", PinnedLevel);
                builder.UseSetting("Serilog:MinimumLevel:Override:Microsoft.AspNetCore.HttpsPolicy", PinnedLevel);
                builder.UseSetting("Serilog:MinimumLevel:Override:Microsoft.AspNetCore.Mvc.Infrastructure.ControllerActionInvoker", PinnedLevel);
            }
            builder.UseSetting("RateLimiting:CertificatePdfPerMinute", "100");
        }

        protected override void ConfigureServices(IServiceCollection services)
        {
            // The real Serilog pipeline of Program.cs (production levels from appsettings.json, scope properties, the
            // enrichers) writes here too: a provider without scopes would miss RequestPath.
            services.AddSingleton<ILogEventSink>(new Capture(Events));
            services.RemoveAll<ICertificatePdfGenerator>();
            services.AddSingleton<ICertificatePdfGenerator>(Pdfs);
            services.PostConfigure<RequestTimeoutOptions>(o =>
                o.Policies[SiteServiceRegistration.SlowRequestPolicy] = new RequestTimeoutPolicy { Timeout = TimeSpan.FromMilliseconds(200) });
        }

        public async Task SeedCertificateAsync()
        {
            using var scope = Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (db.Enrollments.Any(e => e.CertificateVerificationCode == Code))
                return;
            var category = new Category("Data", "بيانات", "logs-category");
            var instructor = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", "/a.jpg", "logs-instructor");
            var course = new Course("Course", "دورة", "logs-course", "Pipelines and warehouses at scale.", "خطوط البيانات والمستودعات.",
                10m, "/img/courses/csharp.svg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published);
            var enrollment = new Enrollment("student-1", course.Id, "Sara Ali", "سارة علي");
            enrollment.MarkCompleted(TestClock.NowUtc, Code);
            db.AddRange(category, instructor, course, enrollment);
            await db.SaveChangesAsync();
        }
    }

    /// <summary>Throws, or waits until the request timeout cancels it (the 504 reaches the error page), or hands over to <see cref="Real"/>.</summary>
    public sealed class FailingPdfs : ICertificatePdfGenerator
    {
        public bool Hangs { get; set; }
        public ICertificatePdfGenerator? Real { get; set; }

        public async Task<byte[]> GetOrGenerateCertificatePdfAsync(CertificateVerificationDto data, Func<CancellationToken, Task<bool>> stillVerifies, CancellationToken ct = default,
            string? signedInUserId = null)
        {
            if (Real is not null)
                return await Real.GetOrGenerateCertificatePdfAsync(data, stillVerifies, ct, signedInUserId);
            if (Hangs)
                await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException("The PDF renderer failed.");
        }

        public void RemoveCachedPdf(string verificationCode) { }
    }

    [Theory]
    [InlineData(false, HttpStatusCode.InternalServerError)]
    [InlineData(true, HttpStatusCode.GatewayTimeout)]
    public async Task AFailedCertificatePdf_IsLoggedWithoutTheCode(bool hangs, HttpStatusCode expected)
    {
        await site.SeedCertificateAsync();
        site.Pdfs.Hangs = hangs;
        site.Events.Clear();

        var response = await site.Visitor().GetAsync($"/verify/{Code}/pdf");

        Assert.Equal(expected, response.StatusCode);
        Assert.Contains(site.Lines, l => l.Contains("verify/{certificateCode}/pdf", StringComparison.Ordinal));
        Assert.DoesNotContain(site.Lines, l => l.Contains(Code, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The hosting log scope put the address on every event of the request (also during the error page's re-execution);
    /// a /verify address is logged as its route instead, and other addresses stay as they are.
    /// </summary>
    [Fact]
    public async Task ACertificateRequest_LogEventsCarryNoCodeInAnyProperty()
    {
        await site.SeedCertificateAsync();
        site.Pdfs.Hangs = false;
        site.Events.Clear();

        var response = await site.Visitor().GetAsync($"/verify/{Code}/pdf");

        Assert.NotEqual(HttpStatusCode.TooManyRequests, response.StatusCode);
        // Only the events of a certificate request: background services log without a request scope, and a straggler
        // of an earlier request may arrive after Clear().
        var certificateEvents = site.Events
            .Where(e => e.Properties.TryGetValue("RequestPath", out var p) &&
                        p is ScalarValue { Value: string path } &&
                        path.StartsWith("/verify/", StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.NotEmpty(certificateEvents);
        Assert.All(certificateEvents, e => Assert.Equal("\"/verify/{certificateCode}\"", e.Properties["RequestPath"].ToString()));
        Assert.DoesNotContain(site.Lines, l => l.Contains(Code, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The I/O exception's message names the cached file (…/CODE.v5.pdf) and the exception handler logs the exception:
    /// a cache failure is rethrown without the path or the inner exception.
    /// </summary>
    [NotAsRootFact]
    public async Task ACachedPdfIoFailure_IsLoggedWithoutTheCode()
    {
        await site.SeedCertificateAsync();
        var root = Path.Combine(Path.GetTempPath(), "madarik-logs-" + Guid.NewGuid().ToString("N"));
        site.Pdfs.Real = new QuestPdfCertificateGenerator(new HostingEnvironment { ContentRootPath = root }, TestClock.New());
        var cached = Path.Combine(root, "App_Data", "certificates", $"{Code}.{QuestPdfCertificateGenerator.LayoutVersion}.pdf");
        await File.WriteAllBytesAsync(cached, [1]);
        try
        {
            HttpResponseMessage response;
            using (UnreadableFile(cached))
            {
                site.Events.Clear();
                response = await site.Visitor().GetAsync($"/verify/{Code}/pdf");
            }

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.DoesNotContain(site.Lines, l => l.Contains(Code, StringComparison.OrdinalIgnoreCase));
            Assert.Contains(site.Lines, l => l.Contains("Certificate PDF cache I/O failed", StringComparison.Ordinal));
        }
        finally
        {
            site.Pdfs.Real = null;
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// MVC's file result executor logs FileDownloadName at Information, so the download name is fixed: the success path
    /// with a real PDF logs no code either.
    /// </summary>
    [Fact]
    public async Task ASuccessfulCertificatePdf_AtInformation_LogsNoCode()
    {
        await site.SeedCertificateAsync();
        var root = Path.Combine(Path.GetTempPath(), "madarik-logs-" + Guid.NewGuid().ToString("N"));
        var real = new QuestPdfCertificateGenerator(new HostingEnvironment { ContentRootPath = root }, TestClock.New());
        site.Pdfs.Real = real;
        try
        {
            // A cold first render takes longer than this site's 200 ms request timeout: write the file first, the request
            // then serves it from the disk cache through the same File(...) result.
            await real.GetOrGenerateCertificatePdfAsync(
                new CertificateVerificationDto(true, Code, "Sara Ali", "سارة علي", "Course", "دورة", TestClock.NowUtc, "https://localhost/verify/" + Code),
                _ => Task.FromResult(true));
            site.Events.Clear();
            var response = await site.Visitor().GetAsync($"/verify/{Code}/pdf");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("madarik-certificate.pdf", response.Content.Headers.ContentDisposition?.FileName);
            Assert.Contains(site.Lines, l => l.Contains("madarik-certificate.pdf", StringComparison.Ordinal));
            Assert.DoesNotContain(site.Lines, l => l.Contains(Code, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            site.Pdfs.Real = null;
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>Windows refuses to read a file open without sharing; elsewhere a file without permissions refuses it.</summary>
    private static IDisposable UnreadableFile(string file)
        => OperatingSystem.IsWindows()
            ? new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None)
            : new NoPermissions(file);

    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private sealed class NoPermissions : IDisposable
    {
        private readonly string _path;
        private readonly UnixFileMode _mode;

        public NoPermissions(string path)
        {
            _path = path;
            _mode = File.GetUnixFileMode(path);
            File.SetUnixFileMode(path, UnixFileMode.None);
        }

        public void Dispose() => File.SetUnixFileMode(_path, _mode);
    }

    /// <summary>
    /// With the hosting events at Information, "Request starting/finished" carry Path and QueryString, and the rendered
    /// message (@m) is built from them: the path is logged as the route and a /verify query string is left out. The
    /// form's ?code= is redirected, and MVC's redirect event carries the target as Destination.
    /// "verify-cert" (10 per minute) is not configurable, so each response is checked not to be a 429 that covers nothing.
    /// </summary>
    [Theory]
    [InlineData("/verify/" + Code, false)]
    [InlineData("/verify/" + Code + "?ref=" + Code, false)]
    [InlineData("/verify?code=" + Code, true)]
    public async Task HostingRequestEvents_AtInformation_CarryNoCertificateCode(string address, bool redirects)
    {
        await site.SeedCertificateAsync();
        site.Pdfs.Hangs = false;
        site.Events.Clear();

        var response = await site.Visitor().GetAsync(address);

        Assert.NotEqual(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Contains(site.Events, e => e.Properties.ContainsKey("Path") && e.Properties.ContainsKey("QueryString"));
        if (redirects)
            Assert.Contains(site.Events, e => e.Properties.ContainsKey("Destination"));
        Assert.DoesNotContain(site.Lines, l => l.Contains(Code, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// ControllerActionInvoker logs the action arguments (certificateCode) at Trace; appsettings.json pins it at Warning,
    /// so lowering the broad Microsoft key to Trace still logs no code.
    /// </summary>
    [Fact]
    public async Task ActionArguments_AtTrace_CarryNoCertificateCode()
    {
        await traceSite.SeedCertificateAsync();
        traceSite.Events.Clear();

        var response = await traceSite.Visitor().GetAsync($"/verify/{Code}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotEmpty(traceSite.Events);
        Assert.DoesNotContain(traceSite.Lines, l => l.Contains(Code, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The sites above override the pins in memory, so this reads the shipped appsettings.json: Routing (Debug: ambient
    /// route values), HttpsPolicy (Debug: the redirect URL) and ControllerActionInvoker (Trace: action arguments) stay at Warning.
    /// </summary>
    [Theory]
    [InlineData("Microsoft.AspNetCore.Routing")]
    [InlineData("Microsoft.AspNetCore.HttpsPolicy")]
    [InlineData("Microsoft.AspNetCore.Mvc.Infrastructure.ControllerActionInvoker")]
    public void ShippedAppSettings_PinTheCategoriesThatLogCertificateCodes_AtWarning(string category)
    {
        var shipped = new ConfigurationBuilder().AddJsonFile(RepoPaths.WebUi("appsettings.json"), optional: false).Build();

        Assert.Equal("Warning", shipped[$"Serilog:MinimumLevel:Override:{category}"]);
    }

    /// <summary>A redirect Destination carries its query string: for a /verify target the event's QueryString is emptied too.</summary>
    [Theory]
    [InlineData("//verify?code=" + Code)]
    [InlineData("https://madarik.example/verify?code=" + Code)]
    public void AVerifyDestination_EmptiesTheQueryString(string destination)
    {
        var logEvent = new LogEvent(DateTimeOffset.UnixEpoch, LogEventLevel.Information, null, MessageTemplate.Empty,
        [
            new LogEventProperty("Destination", new ScalarValue(destination)),
            new LogEventProperty("QueryString", new ScalarValue("?code=" + Code)),
        ]);

        new CertificatePathLogEnricher().Enrich(logEvent, null!);

        Assert.Equal("\"/verify\"", logEvent.Properties["Destination"].ToString());
        Assert.Equal("\"\"", logEvent.Properties["QueryString"].ToString());
    }

    [Theory]
    [InlineData("//verify?code=" + Code, "/verify")]
    [InlineData("https://x/verify?code=" + Code, "/verify")]
    [InlineData("///verify/" + Code, "/verify/{certificateCode}")]
    [InlineData("https://x/verify", "/verify")]
    [InlineData("/verify/" + Code, "/verify/{certificateCode}")]
    [InlineData("/VERIFY/" + Code + "/pdf", "/verify/{certificateCode}")]
    [InlineData("/verify?code=" + Code, "/verify")]
    [InlineData("/verify/" + Code + "#top", "/verify/{certificateCode}")]
    [InlineData("//verify/" + Code, "/verify/{certificateCode}")]
    [InlineData("/verify/?code=" + Code, "/verify/")]
    [InlineData("https://madarik.example/verify/" + Code, "/verify/{certificateCode}")]
    [InlineData("https://madarik.example/courses/csharp", null)]
    [InlineData("/verify", null)]
    [InlineData("/verifying/" + Code, null)]
    [InlineData("/courses/csharp", null)]
    [InlineData("", null)]
    public void OnlyAddressesBelowVerify_AreLoggedAsTheRoute(string path, string? logged)
        => Assert.Equal(logged, CertificatePathLogEnricher.Redact(path));

    [Theory]
    [InlineData("/verify/" + Code)]
    [InlineData("/verify/" + Code + "/pdf")]
    public void CertificateRequests_AreNotTraced(string path)
        => Assert.True(TelemetryExtensions.IsIgnored(new PathString(path)));

    private sealed class Capture(ConcurrentQueue<LogEvent> events) : ILogEventSink
    {
        public void Emit(LogEvent logEvent) => events.Enqueue(logEvent);
    }
}
