using Microsoft.AspNetCore.Identity;

namespace Madarik.Infrastructure.Identity;

/// <summary>
/// Identity's describer plus the site's own password rules (PasswordStrengthValidator). The English texts here are only
/// the fallback: the WebUI registers a localized subclass, so every Identity message reaches the user in the page language.
/// </summary>
public class MadarikIdentityErrorDescriber : IdentityErrorDescriber
{
    public virtual IdentityError PasswordBreached() => new()
    { Code = nameof(PasswordBreached), Description = "This password appears in known data breaches. Choose a less common password." };

    public virtual IdentityError PasswordContainsEmail() => new()
    { Code = nameof(PasswordContainsEmail), Description = "The password cannot contain part of your email address." };

    public virtual IdentityError PasswordRepeatedChars() => new()
    { Code = nameof(PasswordRepeatedChars), Description = "The password cannot repeat the same character 4 or more times in a row." };

    /// <summary>The describer the manager uses, or the English fallback outside the site (tests, tools).</summary>
    public static MadarikIdentityErrorDescriber From(IdentityErrorDescriber? describer)
        => describer as MadarikIdentityErrorDescriber ?? new MadarikIdentityErrorDescriber();
}
