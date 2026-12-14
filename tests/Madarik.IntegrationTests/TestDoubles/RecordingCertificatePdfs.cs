using Madarik.Application.Common.Interfaces;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>Records the certificate codes whose stored PDF files were asked to be deleted.</summary>
public sealed class RecordingCertificatePdfs : ICertificatePdfGenerator
{
    public List<string> Removed { get; } = [];

    public Task<byte[]> GetOrGenerateCertificatePdfAsync(
        CertificateVerificationDto data, Func<CancellationToken, Task<bool>> stillVerifies, CancellationToken ct = default,
        string? signedInUserId = null)
        => Task.FromResult(Array.Empty<byte>());

    public void RemoveCachedPdf(string verificationCode) => Removed.Add(verificationCode);
}
