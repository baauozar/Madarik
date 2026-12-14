using Serilog.Core;
using Serilog.Events;

namespace Madarik.WebUI.Helpers;

/// <summary>
/// ASP.NET Core's hosting log scope puts RequestPath on every event of a request (also during the error page's
/// re-execution), and the hosting "Request starting/finished" events (Information, off by default) carry Path and
/// QueryString, and MVC's redirect event carries Destination. A /verify address carries a certificate code, which
/// names a person, so it is logged as the route and its query string (the search form's ?code=) is left out; every
/// other address stays as it is for debugging.
/// </summary>
public sealed class CertificatePathLogEnricher : ILogEventEnricher
{
    /// <summary>The certificate pages; shared with the tracing filter (<see cref="Extensions.TelemetryExtensions"/>).</summary>
    public const string VerifySegment = "/verify";
    internal const string VerifyRoute = "/verify/{certificateCode}";

    // Destination: MVC's "Executing RedirectResult" event (the verify form redirects ?code= to /verify/{code}).
    private static readonly string[] PathProperties = ["RequestPath", "Path", "Destination"];
    private const string QueryString = "QueryString";

    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        foreach (var name in PathProperties)
        {
            if (logEvent.Properties.TryGetValue(name, out var value) && value is ScalarValue { Value: string path })
            {
                if (Redact(path) is { } redacted)
                    logEvent.AddOrUpdateProperty(new LogEventProperty(name, new ScalarValue(redacted)));
                if (IsVerify(PathOnly(path), out _) && logEvent.Properties.ContainsKey(QueryString))
                    logEvent.AddOrUpdateProperty(new LogEventProperty(QueryString, new ScalarValue(string.Empty)));
            }
        }
    }

    /// <summary>
    /// The route for an address below /verify (segment match, any case), /verify alone for the bare form with a query
    /// string (a redirect Destination such as /verify?code=...); null for every other address.
    /// </summary>
    internal static string? Redact(string address)
    {
        var path = PathOnly(address);
        if (!IsVerify(path, out var rest))
            return null;
        if (rest.HasValue && rest != "/")
            return VerifyRoute;
        return path.Length == address.Length ? null : path;
    }

    // A Destination keeps its query string and fragment (and may be absolute); PathString matching needs the path alone.
    // A client may send //verify/CODE, so repeated leading slashes collapse; %2Fverify is not decoded, never routes and 404s.
    // A protocol-relative //host/verify/CODE is left alone: only a redirect to a foreign host would carry it.
    private static string PathOnly(string address)
    {
        string path;
        if (Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
            path = uri.AbsolutePath;
        else
        {
            var end = address.AsSpan().IndexOfAny('?', '#');
            path = end < 0 ? address : address[..end];
        }
        return path.StartsWith("//", StringComparison.Ordinal) ? "/" + path.TrimStart('/') : path;
    }

    private static bool IsVerify(string path, out PathString rest)
    {
        rest = default;
        return path.StartsWith('/') &&   // PathString refuses a value without the leading slash
               new PathString(path).StartsWithSegments(VerifySegment, StringComparison.OrdinalIgnoreCase, out rest);
    }
}
