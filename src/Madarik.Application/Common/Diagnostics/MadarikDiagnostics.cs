using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Madarik.Application.Common.Diagnostics;

/// <summary>
/// The platform's own source of traces and metrics. It relies only on System.Diagnostics (part of .NET),
/// so the Application layer knows nothing about OpenTelemetry; WebUI is what exports this data over OTLP.
/// </summary>
public static class MadarikDiagnostics
{
    public const string Name = "Madarik";

    public static readonly ActivitySource ActivitySource = new(Name);

    public static readonly Meter Meter = new(Name);

    /// <summary>Duration of each command/query through Mediator, tagged with the request name and its outcome.</summary>
    public static readonly Histogram<double> RequestDuration = Meter.CreateHistogram<double>(
        "madarik.request.duration", unit: "s", description: "Duration of Mediator commands and queries.");

    public static readonly Counter<long> EnrollmentsCreated = Meter.CreateCounter<long>(
        "madarik.enrollments.created", description: "New paid or free course enrollments.");

    public static readonly Counter<long> CoursesCompleted = Meter.CreateCounter<long>(
        "madarik.courses.completed", description: "Enrollments that reached 100% and issued a certificate.");

    /// <summary>Tagged with outcome = sent | failed.</summary>
    public static readonly Counter<long> EmailsProcessed = Meter.CreateCounter<long>(
        "madarik.emails.processed", description: "Outbox emails handed to the SMTP sender.");

    /// <summary>Tagged with kind = form | api.</summary>
    public static readonly Counter<long> RateLimitRejections = Meter.CreateCounter<long>(
        "madarik.ratelimit.rejections", description: "Requests rejected by ASP.NET rate limiting.");
}
