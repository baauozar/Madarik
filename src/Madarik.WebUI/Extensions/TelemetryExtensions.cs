using System.Reflection;
using Madarik.Application.Common.Diagnostics;
using Madarik.WebUI.Helpers;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Madarik.WebUI.Extensions;

/// <summary>
/// OpenTelemetry: tracing (HTTP -> Mediator -> SQL -> HttpClient) and metrics (ASP.NET, Kestrel, .NET runtime, EF Core, platform metrics).
/// OTLP export is enabled only if OTEL_EXPORTER_OTLP_ENDPOINT is set (an environment variable or user-secrets),
/// and without it nothing is sent anywhere. Logs stay in Serilog with TraceId/SpanId to link them with traces.
/// </summary>
public static class TelemetryExtensions
{
    private const string OtlpEndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";

    // Static files and health checks: noise with no value in tracing. /verify: the span's url.path would carry the
    // certificate code, which names a person.
    private static readonly string[] IgnoredPathPrefixes = ["/health", "/css", "/js", "/fonts", "/img", "/images", "/lib", "/favicon", CertificatePathLogEnricher.VerifySegment];

    public static WebApplicationBuilder AddMadarikTelemetry(this WebApplicationBuilder builder)
    {
        var version = typeof(TelemetryExtensions).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "1.0.0";

        var telemetry = builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource
                .AddService(serviceName: "Madarik.WebUI", serviceVersion: version)
                .AddAttributes([new KeyValuePair<string, object>("deployment.environment.name", builder.Environment.EnvironmentName)]))
            .WithTracing(tracing => tracing
                .AddSource(MadarikDiagnostics.Name)
                .AddAspNetCoreInstrumentation(options =>
                {
                    options.RecordException = true;
                    options.Filter = context => !IsIgnored(context.Request.Path);
                })
                .AddHttpClientInstrumentation()
                .AddSqlClientInstrumentation())
            .WithMetrics(metrics => metrics
                .AddMeter(MadarikDiagnostics.Name)
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddMeter(
                    "System.Runtime",                       // GC, memory, the ThreadPool (built in since .NET 9)
                    "Microsoft.AspNetCore.RateLimiting",
                    "Microsoft.AspNetCore.Identity",        // sign-in, 2FA, account creation (.NET 10)
                    "Microsoft.EntityFrameworkCore"));

        if (!string.IsNullOrWhiteSpace(builder.Configuration[OtlpEndpointKey]))
            telemetry.UseOtlpExporter();

        return builder;
    }

    internal static bool IsIgnored(PathString path)
    {
        foreach (var prefix in IgnoredPathPrefixes)
        {
            if (path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }
}
