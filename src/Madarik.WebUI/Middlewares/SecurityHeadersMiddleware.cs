using Madarik.Infrastructure.HumanCheck;
using Madarik.WebUI.Filters;
using Microsoft.Extensions.Options;

namespace Madarik.WebUI.Middlewares;

public sealed class SecurityHeadersMiddleware(RequestDelegate next, IOptions<TurnstileOptions> humanCheck)
{
    /// <summary>Cloudflare Turnstile's script and challenge frame, allowed only on the pages and posts that carry the widget.</summary>
    public const string HumanCheckSource = "https://challenges.cloudflare.com";

    public async Task InvokeAsync(HttpContext context)
    {
        // No nonce: the site has no inline script at all (every script is a file under /js), so 'self' is the whole
        // script policy. A per-request nonce nothing used only widened it for an injected <script nonce=...>.
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;

            headers["X-Content-Type-Options"] = "nosniff";
            headers["X-Frame-Options"] = "SAMEORIGIN";
            headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=()";
            headers["X-Permitted-Cross-Domain-Policies"] = "none";
            headers["Cross-Origin-Opener-Policy"] = "same-origin";

            // This middleware runs before routing: the endpoint is known only now, when the response starts.
            var humanCheckSource = humanCheck.Value.IsOn && context.GetEndpoint()?.Metadata.GetMetadata<IHumanCheckEndpoint>() is not null
                ? " " + HumanCheckSource
                : string.Empty;

            headers["Content-Security-Policy"] =
                $"default-src 'self'; " +
                $"script-src 'self'{humanCheckSource}; " + // Without unsafe-eval: we use the Alpine build made for CSP
                                                           // No external fonts, images or connections. style-src-attr allows only numeric style properties (--p for progress bars),
                                                           // not <style> blocks (which allow data theft with CSS selectors). 'self' in connect-src includes wss to the same site (SignalR).
                $"style-src 'self'; " +
                $"style-src-attr 'unsafe-inline'; " +
                $"font-src 'self'; " +
                $"img-src 'self' data:; " +
                $"frame-src 'self' https://www.youtube-nocookie.com https://player.vimeo.com{humanCheckSource}; " +
                $"connect-src 'self'; " +
                $"object-src 'none'; " +
                $"base-uri 'self'; " +
                $"form-action 'self'; " +
                $"frame-ancestors 'self';";

            return Task.CompletedTask;
        });

        await next(context);
    }
}
