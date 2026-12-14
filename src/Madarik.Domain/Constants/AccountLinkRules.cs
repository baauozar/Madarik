namespace Madarik.Domain.Constants;

/// <summary>
/// How long a password-reset, email-confirmation or email-change link works. Identity reads it, and these texts state it
/// as "2 hours", so change them together: the confirmation email (<c>EmailTemplates.BuildEmailConfirmation</c>, derived from this value),
/// the reset email (<c>EmailTemplates.BuildPasswordResetEmail</c>), the
/// email-change email (<c>RequestEmailChangeCommandHandler</c>) and the resx key
/// <c>Ctl_SiteAccountSecurity_EmailChangeLinkSent</c> (AccountLinkTextsPromiseTheTokenLifetime checks them).
/// </summary>
public static class AccountLinkRules
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(2);
}
