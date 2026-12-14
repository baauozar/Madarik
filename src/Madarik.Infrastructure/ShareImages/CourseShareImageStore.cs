using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Madarik.Application.Common.Interfaces;
using Madarik.Infrastructure.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;

namespace Madarik.Infrastructure.ShareImages;

/// <summary>
/// The stored share images: {uploads}/og/{courseId}-{ar|en}-{fingerprint}.png. The fingerprint is a hash of everything the
/// card shows (title, category, instructor, lessons, length, price, cover file), so any change gets a new file name and
/// crawlers fetch it again; the older file of the same course and language is deleted.
/// </summary>
public sealed class CourseShareImageStore(IWebHostEnvironment environment, IConfiguration configuration) : ICourseShareImages
{
    public const string Folder = "og";

    /// <summary>Raised when the drawing changes, so every stored card is drawn again after a deployment.</summary>
    private const string RendererVersion = "1";

    /// <summary>The shipped cover drawn when a course's own cover cannot be used.</summary>
    public const string PlaceholderCover = "/img/courses/course-placeholder-1.svg";

    private readonly ConcurrentDictionary<(Guid CourseId, bool Arabic), string> _current = new();
    private readonly Lock _indexLock = new();
    private bool _indexed;

    private string UploadsRoot => UploadStorage.ResolveRoot(configuration, environment);
    private string Directory => Path.Combine(UploadsRoot, Folder);

    public string? StoredPath(Guid courseId, bool arabic)
    {
        EnsureIndexed();
        return _current.TryGetValue((courseId, arabic), out var name) ? $"{UploadStorage.RequestPath}/{Folder}/{name}" : null;
    }

    public bool IsCurrent(Guid courseId, bool arabic, string fingerprint)
    {
        EnsureIndexed();
        return _current.TryGetValue((courseId, arabic), out var name) && name == FileName(courseId, arabic, fingerprint);
    }

    public async Task SaveAsync(Guid courseId, bool arabic, string fingerprint, byte[] png, CancellationToken ct)
    {
        EnsureIndexed();
        System.IO.Directory.CreateDirectory(Directory);
        var name = FileName(courseId, arabic, fingerprint);
        var path = Path.Combine(Directory, name);
        var temp = path + ".tmp";
        await File.WriteAllBytesAsync(temp, png, ct);
        File.Move(temp, path, overwrite: true);   // a reader never sees half a file
        _current[(courseId, arabic)] = name;

        foreach (var old in System.IO.Directory.EnumerateFiles(Directory, $"{courseId:N}-{Language(arabic)}-*.png"))
            if (!string.Equals(Path.GetFileName(old), name, StringComparison.OrdinalIgnoreCase))
                TryDelete(old);
    }

    /// <summary>
    /// The cover the card draws: a local file only, never a fetched URL. SVG is drawn only for the shipped files under /img/
    /// (users can never upload SVG: uploads are re-encoded to WebP); an SVG under /uploads/, an external link, a missing
    /// file or no cover at all draws the shipped placeholder instead.
    /// </summary>
    public (string? File, bool IsSvg) ResolveCover(string? url)
    {
        var isSvg = url?.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) == true;
        var shipped = url?.StartsWith("/img/", StringComparison.OrdinalIgnoreCase) == true;
        if (CoverFile(url) is { } file && (!isSvg || shipped) && File.Exists(file))
            return (file, isSvg);
        return CoverFile(PlaceholderCover) is { } placeholder && File.Exists(placeholder) ? (placeholder, true) : (null, false);
    }

    /// <summary>
    /// Deletes the images of every course not in <paramref name="publishedCourseIds"/> (deleted, unpublished or archived since),
    /// so the folder holds only cards a page can still name. Returns how many files went.
    /// </summary>
    public int RemoveAllExcept(IReadOnlySet<Guid> publishedCourseIds)
    {
        EnsureIndexed();
        var removed = 0;
        foreach (var key in _current.Keys.Where(k => !publishedCourseIds.Contains(k.CourseId)).ToList())
        {
            if (_current.TryRemove(key, out var name))
            {
                TryDelete(Path.Combine(Directory, name));
                removed++;
            }
        }
        return removed;
    }

    /// <summary>Hash of what the card shows; the cover is identified by the file drawn plus its size and time.</summary>
    public string Fingerprint(CourseShareCard card, string? coverUrl)
    {
        var cover = ResolveCover(coverUrl).File is { } file
            ? $"{file}|{new FileInfo(file).Length}|{File.GetLastWriteTimeUtc(file).Ticks}"
            : string.Empty;
        var text = string.Join('\u001F', RendererVersion, card.Arabic, card.Title, card.Category, card.InstructorName,
            card.LessonCount, card.DurationMinutes, card.Price.ToString(System.Globalization.CultureInfo.InvariantCulture), cover);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];
    }

    /// <summary>
    /// The cover file on disk for a site-relative link (/img/... in wwwroot, /uploads/... in the uploads folder), or null for
    /// anything else (an external link is never fetched). The resolved path must stay inside its folder.
    /// </summary>
    public string? CoverFile(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !url.StartsWith('/') || url.StartsWith("//", StringComparison.Ordinal) || url.Contains('?'))
            return null;
        var (root, relative) = url.StartsWith(UploadStorage.RequestPath + "/", StringComparison.OrdinalIgnoreCase)
            ? (UploadsRoot, url[(UploadStorage.RequestPath.Length + 1)..])
            : (environment.WebRootPath, url.TrimStart('/'));
        if (string.IsNullOrEmpty(root))
            return null;
        var full = Path.GetFullPath(Path.Combine(root, relative));
        var inside = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return full.StartsWith(inside, StringComparison.OrdinalIgnoreCase) ? full : null;
    }

    private static string FileName(Guid courseId, bool arabic, string fingerprint) => $"{courseId:N}-{Language(arabic)}-{fingerprint}.png";

    private static string Language(bool arabic) => arabic ? "ar" : "en";

    /// <summary>Reads the folder once, so a restart keeps serving the images already drawn.</summary>
    private void EnsureIndexed()
    {
        if (_indexed)
            return;
        lock (_indexLock)
        {
            if (_indexed)
                return;
            if (System.IO.Directory.Exists(Directory))
            {
                foreach (var file in new DirectoryInfo(Directory).EnumerateFiles("*.png").OrderBy(f => f.LastWriteTimeUtc))
                {
                    var parts = Path.GetFileNameWithoutExtension(file.Name).Split('-');
                    if (parts.Length == 3 && Guid.TryParseExact(parts[0], "N", out var courseId) && parts[1] is "ar" or "en")
                        _current[(courseId, parts[1] == "ar")] = file.Name;
                }
            }
            _indexed = true;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // Still open by a reader: the next save of this course removes it.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
