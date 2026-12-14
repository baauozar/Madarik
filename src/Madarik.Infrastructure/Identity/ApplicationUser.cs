using Microsoft.AspNetCore.Identity;

namespace Madarik.Infrastructure.Identity;

public sealed class ApplicationUser : IdentityUser
{
    public string FullNameEn { get; set; } = string.Empty;
    public string FullNameAr { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    /// <summary>Set by whoever creates the account, with the TimeProvider time (IdentityRegistrationService, the admin, the demo data).</summary>
    public DateTime CreatedAtUtc { get; set; }

    /// <summary>
    /// When the person confirmed at sign-up that they are 18 or older and accept the Terms and Privacy (TimeProvider).
    /// Null for accounts created before the checkbox existed, by an admin or by the demo seeder.
    /// </summary>
    public DateTime? TermsAcceptedAtUtc { get; set; }

    /// <summary>"ar" or "en": the language of email. Saved at registration, on language switch and on sign-in, so mail does not arrive in the language of whoever triggered it.</summary>
    [System.ComponentModel.DataAnnotations.MaxLength(5)]
    public string? PreferredLanguage { get; set; }

    public string ResolveFullName(bool preferArabic)
    {
        if (preferArabic)
        {
            if (!string.IsNullOrWhiteSpace(FullNameAr)) return FullNameAr.Trim();
            if (!string.IsNullOrWhiteSpace(FullNameEn)) return FullNameEn.Trim();
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(FullNameEn)) return FullNameEn.Trim();
            if (!string.IsNullOrWhiteSpace(FullNameAr)) return FullNameAr.Trim();
        }

        return !string.IsNullOrWhiteSpace(DisplayName) ? DisplayName.Trim() : "Student";
    }

    public string ResolveDisplayName(bool preferArabic)
    {
        if (!string.IsNullOrWhiteSpace(DisplayName))
            return DisplayName.Trim();

        return ResolveFullName(preferArabic);
    }
}
