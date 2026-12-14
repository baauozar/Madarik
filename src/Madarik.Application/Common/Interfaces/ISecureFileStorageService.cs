namespace Madarik.Application.Common.Interfaces;

public interface ISecureFileStorageService
{
    Task<string> SaveSecureImageAsync(
        Stream fileStream,
        string originalFileName,
        long fileSize,
        string subFolder,
        CancellationToken ct = default);

    /// <summary>
    /// Deletes an image uploaded by this site (/uploads/&lt;folder&gt;/&lt;guid&gt;.webp) and nothing else: seeded images in /img are not touched.
    /// Best effort: a failed delete does not throw.
    /// </summary>
    Task DeleteUploadedImageAsync(string? url, CancellationToken ct = default);
}
