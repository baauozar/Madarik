using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;

namespace Madarik.Infrastructure.Security;

/// <summary>
/// Where uploaded files live on the server disk. In production it is outside the publish folder (Storage:UploadsPath), so a deployment that
/// replaces the site folder does not wipe it, and it is included in the backup. The public link is always /uploads/... (CSP img-src 'self').
/// </summary>
public static class UploadStorage
{
    public const string ConfigKey = "Storage:UploadsPath";
    public const string RequestPath = "/uploads";

    /// <summary>The full path of the folder. Empty = wwwroot/uploads (development and tests); a relative path is resolved from the content root.</summary>
    public static string ResolveRoot(IConfiguration configuration, IWebHostEnvironment environment)
    {
        var configured = configuration[ConfigKey];
        return string.IsNullOrWhiteSpace(configured)
            ? Path.GetFullPath(Path.Combine(environment.WebRootPath, "uploads"))
            : Path.GetFullPath(configured.Trim(), environment.ContentRootPath);
    }

    /// <summary>Is the path inside the root? Compared with a trailing separator so a sibling such as "/uploads-evil" never matches "/uploads".</summary>
    public static bool IsInside(string root, string path)
        => path.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>Is the folder inside wwwroot? Then the ordinary UseStaticFiles serves it and no second provider is registered.</summary>
    public static bool IsInsideWebRoot(string root, IWebHostEnvironment environment)
    {
        var webRoot = Path.GetFullPath(environment.WebRootPath).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return (root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar)
            .StartsWith(webRoot, StringComparison.OrdinalIgnoreCase);
    }
}
