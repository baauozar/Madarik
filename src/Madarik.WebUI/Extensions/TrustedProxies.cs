using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace Madarik.WebUI.Extensions;

/// <summary>ForwardedHeaders: KnownProxies and KnownIPNetworks from App:TrustedProxies, set once here.</summary>
public static class TrustedProxies
{
    public const string ConfigKey = "App:TrustedProxies";

    /// <summary>Registers the forwarded-header options and returns the configured entries (for the startup guard).</summary>
    public static string[] AddTrustedProxies(this WebApplicationBuilder builder)
    {
        var trustedProxies = builder.Configuration.GetSection(ConfigKey).Get<string[]>() ?? [];

        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            // App:ForwardLimit = the number of proxies in front of the app (default 2). With more trusted hops than the limit
            // (Cloudflare -> load balancer -> nginx), the client IP became the edge's, and every per-IP limit one shared bucket.
            options.ForwardLimit = ForwardedHops.Limit(builder.Configuration);

            foreach (var entry in trustedProxies)
                Trust(options, entry);
        });

        return trustedProxies;
    }

    private static void Trust(ForwardedHeadersOptions options, string entry)
    {
        if (string.IsNullOrWhiteSpace(entry))
            return;

        var trimmed = entry.Trim();
        if (trimmed.Contains('/', StringComparison.Ordinal))
        {
            // The network as written, not a fixed range
            if (System.Net.IPNetwork.TryParse(trimmed, out var network))
            {
                options.KnownIPNetworks.Add(network);
                return;
            }
        }
        else if (IPAddress.TryParse(trimmed, out var proxyIp))
        {
            options.KnownProxies.Add(proxyIp);
            return;
        }

        // A value that is not understood used to be ignored silently, leaving the proxy untrusted with nobody noticing.
        throw new InvalidOperationException($"App:TrustedProxies contains an invalid IP or CIDR: '{trimmed}'.");
    }
}
