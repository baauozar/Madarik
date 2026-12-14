using System.Buffers;
using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Exceptions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using SkiaSharp;

namespace Madarik.Infrastructure.Security;

public sealed class SecureFileStorageService(IWebHostEnvironment environment, IConfiguration configuration) : ISecureFileStorageService
{
    private const long MaxFileSizeBytes = 5 * 1024 * 1024; // 5 MB Strict Limit

    // Magic Numbers (File Signatures)
    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static ReadOnlySpan<byte> JpegSignature => [0xFF, 0xD8, 0xFF];
    private static ReadOnlySpan<byte> RiffSignature => "RIFF"u8;
    private static ReadOnlySpan<byte> WebpSignature => "WEBP"u8;

    public async Task<string> SaveSecureImageAsync(
        Stream fileStream,
        string originalFileName,
        long fileSize,
        string subFolder,
        CancellationToken ct = default)
    {
        // A file that is not a valid image is a user error, not a server error: a clear message and a return to the form instead of a 500 page.
        try
        {
            return await SaveCoreAsync(fileStream, fileSize, subFolder, ct);
        }
        catch (InvalidOperationException)
        {
            throw new BusinessRuleException(
                "The image could not be used. Upload a PNG, JPG or WebP file up to 5 MB.",
                "تعذر استخدام الصورة. ارفع ملف PNG أو JPG أو WebP حتى 5 ميجابايت.");
        }
    }

    private static readonly System.Text.RegularExpressions.Regex OwnUploadUrl = new(
        @"^/uploads/([a-z0-9_-]+)/([0-9a-f]{32})\.webp$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    public Task DeleteUploadedImageAsync(string? url, CancellationToken ct = default)
    {
        var match = OwnUploadUrl.Match(url ?? string.Empty);
        if (!match.Success)
            return Task.CompletedTask;

        try
        {
            var storageRoot = UploadStorage.ResolveRoot(configuration, environment);
            var path = Path.GetFullPath(Path.Combine(storageRoot, match.Groups[1].Value, match.Groups[2].Value + ".webp"));
            if (UploadStorage.IsInside(storageRoot, path) && File.Exists(path))
                File.Delete(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        return Task.CompletedTask;
    }

    private async Task<string> SaveCoreAsync(Stream fileStream, long fileSize, string subFolder, CancellationToken ct)
    {
        if (fileStream is null || fileSize <= 0 || fileSize > MaxFileSizeBytes)
            throw new InvalidOperationException("Invalid file size. Maximum allowed size is 5 MB.");

        // 1. Sanitize subfolder against Path Traversal
        var safeFolder = Path.GetFileName(subFolder.Trim());
        if (string.IsNullOrWhiteSpace(safeFolder))
            safeFolder = "uploads";

        // 2. Zero-GC Magic Number Inspection using ArrayPool<byte>
        byte[] headerBuffer = ArrayPool<byte>.Shared.Rent(12);
        string verifiedExtension;
        try
        {
            fileStream.Position = 0;
            int bytesRead = await fileStream.ReadAsync(headerBuffer.AsMemory(0, 12), ct);
            if (bytesRead < 12)
                throw new InvalidOperationException("File is corrupted or too small to verify signature.");

            verifiedExtension = ValidateMagicNumbers(headerBuffer.AsSpan(0, 12));
            fileStream.Position = 0;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(headerBuffer, clearArray: true);
        }

        // 3. Decode and re-encode: only freshly encoded pixels reach the disk, so EXIF (GPS location),
        //    polyglot payloads and anything appended to the file are dropped. Always stored as WebP (keeps transparency).
        _ = verifiedExtension;
        // One decode holds up to ~100 MB of native memory (more for a rotated photo), and the "forms" limit counts
        // requests, not how many run at once: without this gate one account's parallel posts could hold gigabytes.
        byte[] cleanImage;
        await ReencodeGate.WaitAsync(ct);
        try
        {
            cleanImage = ReencodeAsWebp(fileStream);
        }
        finally
        {
            ReencodeGate.Release();
        }

        // 4. Generate Cryptographically Safe GUID Filename & Resolve Canonical Path
        var safeFileName = $"{Guid.NewGuid():N}.webp";
        var storageRoot = UploadStorage.ResolveRoot(configuration, environment);
        var uploadsRoot = Path.GetFullPath(Path.Combine(storageRoot, safeFolder));

        if (!UploadStorage.IsInside(storageRoot, uploadsRoot))
            throw new UnauthorizedAccessException("Path traversal attempt blocked.");

        Directory.CreateDirectory(uploadsRoot);
        var fullPhysicalPath = Path.Combine(uploadsRoot, safeFileName);

        await using var outputStream = new FileStream(
            fullPhysicalPath,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 4096,
            useAsync: true);

        await outputStream.WriteAsync(cleanImage, ct);

        return $"/uploads/{safeFolder}/{safeFileName}";
    }

    /// <summary>Re-encodes running at once on this server (the whole process shares it: the service is scoped).</summary>
    internal static readonly SemaphoreSlim ReencodeGate = new(MaxParallelReencodes, MaxParallelReencodes);
    internal const int MaxParallelReencodes = 2;

    // 25 MP (a 6000 x 4000 phone photo): larger images are refused before decoding, so a tiny "decompression bomb" file
    // cannot allocate gigabytes. One decode stays near 100 MB (4 bytes a pixel); the bitmaps are made immutable before an
    // image is taken from them, so Skia shares their pixels instead of copying them, and a rotated photo adds one upright
    // copy. ReencodeGate bounds how many of these run at once.
    public const long MaxPixels = 25_000_000;

    public static byte[] ReencodeAsWebp(Stream input, int quality = 85)
    {
        using var codec = SKCodec.Create(input)
            ?? throw new InvalidOperationException("Security Violation: the image could not be decoded.");

        var info = codec.Info;
        if (info.Width <= 0 || info.Height <= 0 || (long)info.Width * info.Height > MaxPixels)
            throw new InvalidOperationException("Security Violation: image dimensions are not allowed.");

        using var decoded = SKBitmap.Decode(codec)
            ?? throw new InvalidOperationException("Security Violation: the image could not be decoded.");

        // Phones store rotation in EXIF; since EXIF is dropped, apply it to the pixels.
        // Upright already (the usual case): encode the decoded pixels themselves instead of a copy.
        decoded.SetImmutable();
        using var rotated = ApplyOrientation(decoded, codec.EncodedOrigin);
        rotated?.SetImmutable();
        using var image = SKImage.FromBitmap(rotated ?? decoded);
        using var data = image.Encode(SKEncodedImageFormat.Webp, quality)
            ?? throw new InvalidOperationException("The image could not be re-encoded.");
        return data.ToArray();
    }

    /// <returns>A new upright bitmap, or null when <paramref name="source"/> is already upright.</returns>
    private static SKBitmap? ApplyOrientation(SKBitmap source, SKEncodedOrigin origin)
    {
        if (origin is SKEncodedOrigin.TopLeft or SKEncodedOrigin.Default)
            return null;

        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var result = new SKBitmap(swap ? source.Height : source.Width, swap ? source.Width : source.Height, source.ColorType, source.AlphaType);
        using var canvas = new SKCanvas(result);
        float w = source.Width, h = source.Height;
        switch (origin)
        {
            case SKEncodedOrigin.TopRight:      // mirrored
                canvas.Translate(w, 0); canvas.Scale(-1, 1); break;
            case SKEncodedOrigin.BottomRight:   // rotated 180
                canvas.Translate(w, h); canvas.RotateDegrees(180); break;
            case SKEncodedOrigin.BottomLeft:    // flipped vertically
                canvas.Translate(0, h); canvas.Scale(1, -1); break;
            case SKEncodedOrigin.RightTop:      // rotated 90 clockwise (most phone portraits)
            case SKEncodedOrigin.LeftTop:       // rare mirrored variant: rotation only
                canvas.Translate(h, 0); canvas.RotateDegrees(90); break;
            case SKEncodedOrigin.LeftBottom:    // rotated 270 clockwise
            case SKEncodedOrigin.RightBottom:   // rare mirrored variant: rotation only
                canvas.Translate(0, w); canvas.RotateDegrees(270); break;
        }
        using var sourceImage = SKImage.FromBitmap(source);
        canvas.DrawImage(sourceImage, 0, 0, new SKSamplingOptions(SKFilterMode.Linear));
        return result;
    }

    private static string ValidateMagicNumbers(ReadOnlySpan<byte> header)
    {
        if (header.Slice(0, 8).SequenceEqual(PngSignature))
            return ".png";

        if (header.Slice(0, 3).SequenceEqual(JpegSignature))
            return ".jpg";

        if (header.Slice(0, 4).SequenceEqual(RiffSignature) &&
            header.Slice(8, 4).SequenceEqual(WebpSignature))
            return ".webp";

        throw new InvalidOperationException("Security Violation: File binary signature does not match allowed image formats (PNG, JPG, WEBP).");
    }
}
