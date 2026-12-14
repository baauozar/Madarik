using Madarik.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Localization;

namespace Madarik.WebUI.Services;

/// <summary>
/// Identity errors that reach the user (registration, reset, password change) in the request language from the resx.
/// They used to appear in English even in the Arabic UI.
/// </summary>
public sealed class LocalizedIdentityErrorDescriber(IStringLocalizer<SharedResource> localizer) : MadarikIdentityErrorDescriber
{
    private IdentityError Error(string code, string key, params object[] args) => new()
    {
        Code = code,
        Description = args.Length == 0 ? localizer[key].Value : localizer[key, args].Value
    };

    public override IdentityError PasswordTooShort(int length) => Error(nameof(PasswordTooShort), "Identity_PasswordTooShort", length);
    public override IdentityError PasswordRequiresUniqueChars(int uniqueChars) => Error(nameof(PasswordRequiresUniqueChars), "Identity_PasswordRequiresUniqueChars", uniqueChars);
    public override IdentityError PasswordRequiresDigit() => Error(nameof(PasswordRequiresDigit), "Identity_PasswordRequiresDigit");
    public override IdentityError PasswordRequiresLower() => Error(nameof(PasswordRequiresLower), "Identity_PasswordRequiresLower");
    public override IdentityError PasswordRequiresUpper() => Error(nameof(PasswordRequiresUpper), "Identity_PasswordRequiresUpper");
    public override IdentityError PasswordRequiresNonAlphanumeric() => Error(nameof(PasswordRequiresNonAlphanumeric), "Identity_PasswordRequiresNonAlphanumeric");
    public override IdentityError PasswordMismatch() => Error(nameof(PasswordMismatch), "Ctl_SiteAccountSecurity_WrongPassword");
    public override IdentityError InvalidToken() => Error(nameof(InvalidToken), "Identity_InvalidToken");
    public override IdentityError DuplicateEmail(string email) => Error(nameof(DuplicateEmail), "Identity_DuplicateEmail");
    public override IdentityError DuplicateUserName(string userName) => Error(nameof(DuplicateUserName), "Identity_DuplicateEmail");
    public override IdentityError InvalidEmail(string? email) => Error(nameof(InvalidEmail), "Validation_Email");
    public override IdentityError DefaultError() => Error(nameof(DefaultError), "Identity_DefaultError");
    public override IdentityError PasswordBreached() => Error(nameof(PasswordBreached), "Identity_PasswordBreached");
    public override IdentityError PasswordContainsEmail() => Error(nameof(PasswordContainsEmail), "Identity_PasswordContainsEmail");
    public override IdentityError PasswordRepeatedChars() => Error(nameof(PasswordRepeatedChars), "Identity_PasswordRepeatedChars");
}
