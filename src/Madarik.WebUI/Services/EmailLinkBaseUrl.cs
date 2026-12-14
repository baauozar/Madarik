using Madarik.Application.Common.Options;
using Microsoft.Extensions.Options;

namespace Madarik.WebUI.Services;

/// <summary>
/// The base of email links (activation, password reset): in development the current request address so it matches your port,
/// and in production App:PublicBaseUrl only (to prevent Host header injection).
/// </summary>
public sealed class EmailLinkBaseUrl(IHostEnvironment environment, IOptions<AppOptions> appOptions)
{
    public string For(HttpRequest request)
        => environment.IsDevelopment()
            ? $"{request.Scheme}://{request.Host}"
            : appOptions.Value.PublicBaseUrl.TrimEnd('/');
}
