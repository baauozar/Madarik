using System.Text.RegularExpressions;
using Madarik.Infrastructure.Security;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Net.Http.Headers;

namespace Madarik.WebUI.Extensions;

/// <summary>
/// Cache-Control for files under wwwroot. Only a URL that changes when the file changes may be immutable: a ?v= content
/// hash (asp-append-version, IconTagHelper, the font URLs written by Scripts/version-css-assets.mjs) or an esbuild chunk
/// whose name holds its hash. Everything else is cached for one day, so a replaced image or sprite reaches visitors by the
/// next day instead of staying stale for a year. Uploaded files (/uploads, from wwwroot or from Storage:UploadsPath) are
/// never immutable, even with ?v=: a removed avatar or thumbnail must leave browser and proxy caches within a day.
/// </summary>
public static partial class StaticFileCaching
{
    public const string Immutable = "public,max-age=31536000,immutable";
    public const string OneDay = "public,max-age=86400";

    // esbuild chunk names end in an 8-character content hash: chunk-UVGTLBBI.js, site-motion-CNGBVRKG.js.
    [GeneratedRegex(@"^/js/.+-[A-Z0-9]{8}\.js$")]
    private static partial Regex HashedChunk();

    public static string CacheControlFor(HttpRequest request)
    {
        if (request.Path.StartsWithSegments(UploadStorage.RequestPath, StringComparison.OrdinalIgnoreCase))
            return OneDay;

        var versioned = !string.IsNullOrEmpty(request.Query["v"]);
        return versioned || HashedChunk().IsMatch(request.Path.Value ?? string.Empty) ? Immutable : OneDay;
    }

    public static void Apply(StaticFileResponseContext context)
        => context.Context.Response.Headers[HeaderNames.CacheControl] = CacheControlFor(context.Context.Request);
}
