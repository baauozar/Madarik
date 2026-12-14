using Microsoft.AspNetCore.Identity;

namespace Madarik.Infrastructure.Identity;

public sealed class PasswordStrengthValidator : IPasswordValidator<ApplicationUser>
{
    private static readonly HashSet<string> BreachedCommonPasswords = new(StringComparer.OrdinalIgnoreCase)
    {
        "Password@123", "Password123!", "Admin@123", "Admin@1234", "Welcome@123",
        "Madarik@123", "Madarik@123", "Qwerty@123", "12345678aA@", "P@ssw0rd123"
    };

    public Task<IdentityResult> ValidateAsync(UserManager<ApplicationUser> manager, ApplicationUser user, string? password)
    {
        var errors = new List<IdentityError>();
        // Messages come from the manager's describer (localized in the WebUI), not English literals.
        var describe = MadarikIdentityErrorDescriber.From(manager.ErrorDescriber);

        // Empty or blank: the length rule (PasswordTooShort, localized) already refuses it.
        if (string.IsNullOrWhiteSpace(password))
            return Task.FromResult(IdentityResult.Failed(describe.PasswordTooShort(manager.Options.Password.RequiredLength)));

        // 1. Check against common leaked dictionaries
        if (BreachedCommonPasswords.Contains(password.Trim()))
        {
            errors.Add(describe.PasswordBreached());
        }

        // 2. Do not allow the password to contain the user's email address
        if (!string.IsNullOrWhiteSpace(user.Email))
        {
            var emailPrefix = user.Email.Split('@')[0];
            if (emailPrefix.Length >= 3 && password.Contains(emailPrefix, StringComparison.OrdinalIgnoreCase))
            {
                errors.Add(describe.PasswordContainsEmail());
            }
        }

        // 3. Do not allow the same character more than 3 times in a row (such as Aaaa123$)
        if (HasExcessiveRepeatedCharacters(password, 4))
        {
            errors.Add(describe.PasswordRepeatedChars());
        }

        return Task.FromResult(errors.Count == 0
            ? IdentityResult.Success
            : IdentityResult.Failed(errors.ToArray()));
    }

    private static bool HasExcessiveRepeatedCharacters(string input, int maxRepeat)
    {
        var count = 1;
        for (var i = 1; i < input.Length; i++)
        {
            if (input[i] == input[i - 1])
            {
                count++;
                if (count >= maxRepeat)
                    return true;
            }
            else
            {
                count = 1;
            }
        }
        return false;
    }
}
