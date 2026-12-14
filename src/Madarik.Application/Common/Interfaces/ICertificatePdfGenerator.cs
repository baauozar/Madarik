namespace Madarik.Application.Common.Interfaces;

/// <summary>
/// The certificate carries the learner's name in Arabic and English as they registered it (they may be the same name).
/// <see cref="OwnerUserId"/> is the learner's account: never shown, it lets the learner's own download skip the share
/// that strangers holding codes compete for.
/// </summary>
public sealed record CertificateVerificationDto(
    bool IsFound,
    string VerificationCode,
    string StudentNameEn,
    string StudentNameAr,
    string CourseTitleEn,
    string CourseTitleAr,
    DateTime CompletedAtUtc,
    string VerificationUrl,
    string? OwnerUserId = null);

/// <summary>Singleton: the per-minute generation limit and the files stored on disk are shared by all requests on this server.</summary>
public interface ICertificatePdfGenerator
{
    /// <summary>
    /// Serves the stored file, or generates and stores it. <paramref name="stillVerifies"/> is asked after a new file is written: if the certificate was revoked
    /// during generation (a refund or account deletion committed after the caller's check, and its deletion of the file ran before this one was written), the file is deleted at once.
    /// <paramref name="signedInUserId"/>: the signed-in caller, or null for a visitor. Visitors share only part of the
    /// server's generation budget, and other accounts a few each, so a few networks or throwaway accounts holding fresh codes
    /// cannot use it all up. The certificate's owner (<see cref="CertificateVerificationDto.OwnerUserId"/>) is outside that
    /// shared budget: only their own few a minute count.
    /// </summary>
    Task<byte[]> GetOrGenerateCertificatePdfAsync(
        CertificateVerificationDto data,
        Func<CancellationToken, Task<bool>> stillVerifies,
        CancellationToken ct = default,
        string? signedInUserId = null);

    /// <summary>
    /// Deletes the stored PDF of a revoked certificate (refund or account deletion). Called only after the commit. It concerns this server's disk;
    /// other servers remove their copy in the periodic cleanup pass. It does not throw.
    /// </summary>
    void RemoveCachedPdf(string verificationCode);
}
