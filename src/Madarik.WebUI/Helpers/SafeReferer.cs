namespace Madarik.WebUI.Helpers;

/// <summary>
/// "Go back to the previous page" from the Referer header, safely: same site only, and the path is really local.
/// A Referer such as https://site//evil.com/x has the same Host but its path "//evil.com/x" takes the browser off the site.
/// </summary>
public static class SafeReferer
{
    public static string? LocalPathOrNull(HttpRequest request)
    {
        if (!Uri.TryCreate(request.Headers.Referer.ToString(), UriKind.Absolute, out var referer) ||
            !string.Equals(referer.Authority, request.Host.Value, StringComparison.OrdinalIgnoreCase))
            return null;

        return IsLocalPath(referer.PathAndQuery) ? referer.PathAndQuery : null;
    }

    /// <summary>"/x" is local; "//x" and "/\x" (which the browser reads as a link to another site) are not local.</summary>
    public static bool IsLocalPath(string? path)
        => !string.IsNullOrEmpty(path) && path[0] == '/' &&
           (path.Length == 1 || (path[1] != '/' && path[1] != '\\'));
}
