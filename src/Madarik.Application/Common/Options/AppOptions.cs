using System.ComponentModel.DataAnnotations;

namespace Madarik.Application.Common.Options;

public sealed class AppOptions
{
    public const string SectionName = "App";

    /// <summary>
    /// The site's public address (canonical, sitemap, email and certificate links). No default value: Development takes it from
    /// appsettings.Development.json, and any other environment must set it (Program.cs refuses to start without a public https address).
    /// </summary>
    [Required(AllowEmptyStrings = false)]
    [Url]
    public string PublicBaseUrl { get; init; } = string.Empty;

    /// <summary>
    /// The "last updated" date on the Privacy and Terms pages (App:LegalLastUpdated, in yyyy-MM-dd format). Set to the date the
    /// version is merged into master; with no value the line is hidden instead of showing an invented date.
    /// </summary>
    public DateOnly? LegalLastUpdated { get; init; }

    /// <summary>
    /// The public contact address on the contact page (App:ContactEmail). The shipped value is a demo address on example.com;
    /// the owner replaces it for a real launch, and an empty value hides the line.
    /// </summary>
    public string ContactEmail { get; init; } = string.Empty;

    /// <summary>An email link to a site page in the email's language (see <see cref="InEmailLanguage"/>).</summary>
    public string BuildAbsoluteUrl(string relativePath, bool isArabic)
    {
        var baseUrl = (PublicBaseUrl ?? string.Empty).TrimEnd('/');
        var path = string.IsNullOrWhiteSpace(relativePath) ? "/" : relativePath.StartsWith('/') ? relativePath : "/" + relativePath;
        return InEmailLanguage(baseUrl + path, isArabic);
    }

    /// <summary>
    /// Arabic is the site's default language, so a bare address opens the Arabic page: the link in an English email
    /// carries ?culture=en (an Arabic one stays bare). The URL has no fragment.
    /// </summary>
    public static string InEmailLanguage(string url, bool isArabic)
        => isArabic ? url : url + (url.Contains('?', StringComparison.Ordinal) ? "&" : "?") + "culture=en";

    /// <summary>
    /// An absolute https address of a public host: no http, no localhost or loopback address, no relative path, and no query or user name.
    /// The rule applies outside Development: canonical and email links built on localhost used to reach visitors and mailboxes.
    /// </summary>
    public static bool IsPublicHttpsUrl(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
            return false;

        return uri.Scheme == Uri.UriSchemeHttps &&
               !uri.IsLoopback &&
               !string.IsNullOrEmpty(uri.Host) &&
               string.IsNullOrEmpty(uri.UserInfo) &&
               string.IsNullOrEmpty(uri.Query) &&
               string.IsNullOrEmpty(uri.Fragment);
    }
}
