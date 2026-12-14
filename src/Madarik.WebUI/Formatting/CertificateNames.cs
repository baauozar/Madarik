using Madarik.Application.Common.Interfaces;

namespace Madarik.WebUI.Formatting;

/// <summary>The learner's two names on the verification page: the page-language name first, and the other beneath it if different.</summary>
public sealed record CertificateNameLines(string Primary, string? Secondary);

public static class CertificateNames
{
    /// <summary>
    /// The page language first; if that name is empty the other name moves up. The second line appears only when the two names differ
    /// (a learner who typed the same name in both fields sees it once).
    /// </summary>
    public static CertificateNameLines ForPage(CertificateVerificationDto certificate, bool isArabic)
    {
        var preferred = (isArabic ? certificate.StudentNameAr : certificate.StudentNameEn)?.Trim() ?? string.Empty;
        var other = (isArabic ? certificate.StudentNameEn : certificate.StudentNameAr)?.Trim() ?? string.Empty;

        if (preferred.Length == 0)
            return new CertificateNameLines(other, null);

        var showOther = other.Length > 0 && !string.Equals(preferred, other, StringComparison.OrdinalIgnoreCase);
        return new CertificateNameLines(preferred, showOther ? other : null);
    }
}
