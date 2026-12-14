namespace Madarik.WebUI.Filters;

/// <summary>
/// Endpoint metadata: this page shows a human-check widget, or this post checks one. Only such responses allow
/// Cloudflare's challenge script and frame in their Content-Security-Policy (<see cref="Middlewares.SecurityHeadersMiddleware"/>).
/// </summary>
public interface IHumanCheckEndpoint;
