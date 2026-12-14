namespace Madarik.WebUI.Helpers;

public static class ClassroomSecurityGuard
{
    private static readonly string[] TrustedGitHosts =
    [
        "github.com",
        "www.github.com",
        "gitlab.com",
        "www.gitlab.com"
    ];

    /// <summary>
    /// Checks that the submitted final project link is a real repository on GitHub or GitLab, over HTTPS only.
    /// </summary>
    public static bool IsValidGitRepositoryUrl(string? repoUrl, out string cleanRepoUrl)
    {
        cleanRepoUrl = string.Empty;
        if (string.IsNullOrWhiteSpace(repoUrl))
            return false;

        if (!Uri.TryCreate(repoUrl.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return false;

        if (!TrustedGitHosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase))
            return false;

        // Make sure there is a real /username/repository path and not just the github.com home page
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2)
            return false;

        cleanRepoUrl = $"https://github.com/{segments[0]}/{segments[1]}";
        if (uri.Host.Contains("gitlab", StringComparison.OrdinalIgnoreCase))
        {
            cleanRepoUrl = $"https://gitlab.com/{segments[0]}/{segments[1]}";
        }

        return true;
    }
}
