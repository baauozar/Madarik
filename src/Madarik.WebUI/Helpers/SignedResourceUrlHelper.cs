using System.Security.Cryptography;
using System.Text;

namespace Madarik.WebUI.Helpers;

public static class SignedResourceUrlHelper
{
    public static string GenerateSignedAttachmentUrl(
        Guid attachmentId,
        string userId,
        IConfiguration configuration,
        DateTimeOffset nowUtc,
        int validMinutes = 10)
    {
        var expiresUnix = nowUtc.AddMinutes(validMinutes).ToUnixTimeSeconds();
        var signature = ComputeHmac(attachmentId, userId, expiresUnix, configuration);
        return $"/student/attachments/download/{attachmentId}?exp={expiresUnix}&sig={signature}";
    }

    public static bool ValidateSignedUrl(
        Guid attachmentId,
        string userId,
        long expiresUnix,
        string providedSignature,
        IConfiguration configuration,
        DateTimeOffset nowUtc)
    {
        if (string.IsNullOrWhiteSpace(providedSignature))
            return false;

        var nowUnix = nowUtc.ToUnixTimeSeconds();
        if (nowUnix > expiresUnix)
            return false; // The temporary link has expired

        var expectedSignature = ComputeHmac(attachmentId, userId, expiresUnix, configuration);

        // Constant-time comparison to prevent timing attacks
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(expectedSignature),
            Encoding.UTF8.GetBytes(providedSignature));
    }

    /// <summary>Checked at startup (Program.cs) so a deployment does not start "healthy" and then return 500 on the first attachment link.</summary>
    public static bool HasValidSigningKey(IConfiguration config)
        => config["Security:AttachmentSigningKey"] is { Length: >= 32 } key && !string.IsNullOrWhiteSpace(key);

    private static string ComputeHmac(Guid attachmentId, string userId, long expiresUnix, IConfiguration config)
    {
        // There is no default key: the old key was written in the code and published on GitHub, so anyone could forge the links
        var secret = config["Security:AttachmentSigningKey"];
        if (string.IsNullOrWhiteSpace(secret) || secret.Length < 32)
        {
            throw new InvalidOperationException(
                "Security:AttachmentSigningKey is missing or shorter than 32 chars. Set it via user-secrets or environment variables.");
        }
        var payload = $"{attachmentId:N}:{userId}:{expiresUnix}";
        var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
