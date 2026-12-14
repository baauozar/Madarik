using Madarik.Application.Common.Interfaces;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>File storage where writing is not allowed: the test does not upload images.</summary>
public sealed class NoFileStorage : ISecureFileStorageService
{
    public Task<string> SaveSecureImageAsync(Stream fileStream, string originalFileName, long fileSize, string subFolder, CancellationToken ct = default)
        => throw new InvalidOperationException("No file may be written in this test.");

    public Task DeleteUploadedImageAsync(string? url, CancellationToken ct = default) => Task.CompletedTask;
}
