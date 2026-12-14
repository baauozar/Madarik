using System.Security.Claims;

namespace Madarik.Application.Common.Security;

/// <summary>
/// The person's full name in both languages, carried in the sign-in cookie so the dashboard shell can greet them by
/// name (it showed the email). Written by the claims factory at sign-in and on every security-stamp refresh.
/// A person who renames their own account (UpdateMyNameCommand, /student/profile) gets a refreshed cookie at once
/// (RefreshSignInAsync after the save). When an admin edits someone else's name nothing more is done on purpose: that
/// person's cookie picks up the new name at the next security-stamp revalidation.
/// </summary>
public static class PersonNameClaims
{
    public const string NameEn = "madarik:name_en";
    public const string NameAr = "madarik:name_ar";

    /// <summary>The name in the page language from the cookie claims (<see cref="PersonName.Pick"/>), else null.</summary>
    public static string? For(ClaimsPrincipal user, bool preferArabic) =>
        PersonName.Pick(user.FindFirst(NameEn)?.Value, user.FindFirst(NameAr)?.Value, preferArabic);
}
