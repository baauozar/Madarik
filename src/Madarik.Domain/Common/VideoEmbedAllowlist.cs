using System.Text.RegularExpressions;

namespace Madarik.Domain.Common;

/// <summary>
/// The single source of the rules for allowed video links (matches frame-src in the CSP).
/// It accepts the ordinary links an instructor pastes and turns them into a safe embed link:
///   youtube.com/watch?v=ID · youtu.be/ID · youtube.com/embed/ID · youtube.com/shorts/ID  →  youtube-nocookie.com/embed/ID
///   vimeo.com/ID · player.vimeo.com/video/ID                                             →  player.vimeo.com/video/ID
///   vimeo.com/ID/HASH · player.vimeo.com/video/ID?h=HASH (unlisted video)                →  player.vimeo.com/video/ID?h=HASH
/// The privacy hash of an unlisted Vimeo video is kept: without it the player refuses to play.
/// </summary>
public static partial class VideoEmbedAllowlist
{
    private const string YoutubeNoCookiePrefix = "https://www.youtube-nocookie.com/embed/";
    private const string VimeoPlayerPrefix = "https://player.vimeo.com/video/";

    [GeneratedRegex("^[A-Za-z0-9_-]{6,20}$")]
    private static partial Regex YoutubeIdRegex();

    [GeneratedRegex("^[0-9]{3,12}$")]
    private static partial Regex VimeoIdRegex();

    [GeneratedRegex("^[0-9a-f]{6,32}$")]
    private static partial Regex VimeoHashRegex();

    /// <summary>Is the link (after conversion) an allowed embed link?</summary>
    public static bool IsAllowed(string? url) => TryNormalize(url, out _);

    /// <summary>Converts the link to the safe embed form, or returns false if it is not from a trusted platform.</summary>
    public static bool TryNormalize(string? url, out string embedUrl)
    {
        embedUrl = string.Empty;
        if (string.IsNullOrWhiteSpace(url))
            return false;

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return false;

        var host = uri.Host.ToLowerInvariant();
        var segments = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);

        string? youtubeId = host switch
        {
            "youtu.be" when segments.Length >= 1 => segments[0],
            "www.youtube.com" or "youtube.com" or "m.youtube.com"
                when segments.Length >= 2 && segments[0] is "embed" or "shorts" or "live" => segments[1],
            "www.youtube.com" or "youtube.com" or "m.youtube.com"
                when segments.Length == 1 && segments[0] == "watch" => GetQueryValue(uri.Query, "v"),
            "www.youtube-nocookie.com" or "youtube-nocookie.com"
                when segments.Length >= 2 && segments[0] == "embed" => segments[1],
            _ => null
        };

        if (youtubeId is not null)
        {
            if (!YoutubeIdRegex().IsMatch(youtubeId))
                return false;
            embedUrl = YoutubeNoCookiePrefix + youtubeId;
            return true;
        }

        string? vimeoId = null, vimeoHash = null;
        if (host == "player.vimeo.com" && segments.Length >= 2 && segments[0] == "video")
        {
            vimeoId = segments[1];
            vimeoHash = GetQueryValue(uri.Query, "h");
        }
        else if (host is "vimeo.com" or "www.vimeo.com")
        {
            // vimeo.com/ID, vimeo.com/ID/HASH, vimeo.com/channels/name/ID: the id is the first segment made of digits.
            var idIndex = Array.FindIndex(segments, s => VimeoIdRegex().IsMatch(s));
            if (idIndex >= 0)
            {
                vimeoId = segments[idIndex];
                vimeoHash = idIndex + 1 < segments.Length ? segments[idIndex + 1] : GetQueryValue(uri.Query, "h");
            }
        }

        if (vimeoId is not null && VimeoIdRegex().IsMatch(vimeoId))
        {
            embedUrl = VimeoPlayerPrefix + vimeoId;
            if (vimeoHash is not null)
            {
                if (!VimeoHashRegex().IsMatch(vimeoHash))
                    return false;
                embedUrl += "?h=" + vimeoHash;
            }
            return true;
        }

        return false;
    }

    private static string? GetQueryValue(string query, string key)
    {
        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = pair.IndexOf('=');
            if (idx > 0 && pair[..idx] == key)
                return Uri.UnescapeDataString(pair[(idx + 1)..]);
        }
        return null;
    }
}
