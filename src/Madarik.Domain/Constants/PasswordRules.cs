namespace Madarik.Domain.Constants;

/// <summary>
/// One source for the password length: the Identity options and every password form read it, so a form can never accept
/// a password that Identity then rejects (or announce a different minimum).
/// </summary>
public static class PasswordRules
{
    /// <summary>NIST/OWASP: length matters more than complexity. The Arabic message writes 12 as a counted noun.</summary>
    public const int MinLength = 12;

    /// <summary>Upper bound on the forms and on the commands (one limit: a longer password never passed the form).</summary>
    public const int MaxLength = 100;
}
