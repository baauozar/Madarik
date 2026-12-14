using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Madarik.WebUI.Filters;

/// <summary>
/// Prevents response compression for pages that show a fixed secret (the two-factor key, recovery codes) next to text the user controls.
/// Compression over HTTPS with a fixed secret allows a BREACH attack (guessing the secret from the response size). Other pages stay compressed;
/// the antiforgery token changes in every response (encrypted by Data Protection), so it is not affected.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class NoResponseCompressionAttribute : ResultFilterAttribute
{
    public override void OnResultExecuting(ResultExecutingContext context)
    {
        var feature = context.HttpContext.Features.Get<IHttpsCompressionFeature>();
        if (feature is not null)
            feature.Mode = HttpsCompressionMode.DoNotCompress;
    }
}
