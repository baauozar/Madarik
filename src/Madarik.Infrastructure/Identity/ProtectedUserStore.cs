using Madarik.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;

namespace Madarik.Infrastructure.Identity;

/// <summary>
/// AspNetUserTokens used to store the authenticator key and recovery codes as plain text: whoever copied the database could generate 2FA codes
/// for any account, including admin accounts. Every read and write of these values passes through here (the authenticator key, and recovery codes
/// through ReplaceCodes/RedeemCode/CountCodes), so they are stored encrypted with the Data Protection keys.
/// Old values are read as they are and SensitiveDataProtectionUpgrade encrypts them at startup.
/// </summary>
public sealed class ProtectedUserStore(
    AppDbContext context,
    IDataProtectionProvider dataProtection,
    IdentityErrorDescriber? describer = null)
    : UserStore<ApplicationUser, IdentityRole, AppDbContext>(context, describer)
{
    public const string Prefix = "ut1:";
    public const string Purpose = "Madarik.Identity.UserTokens.v1";

    private readonly IDataProtector _protector = dataProtection.CreateProtector(Purpose);

    public override Task SetTokenAsync(ApplicationUser user, string loginProvider, string name, string? value, CancellationToken cancellationToken)
        => base.SetTokenAsync(user, loginProvider, name, Protect(_protector, value), cancellationToken);

    public override async Task<string?> GetTokenAsync(ApplicationUser user, string loginProvider, string name, CancellationToken cancellationToken)
        => Unprotect(_protector, await base.GetTokenAsync(user, loginProvider, name, cancellationToken));

    /// <summary>
    /// Identity splits the stored codes on ';' and looks the code up in the list: with no codes stored the list is one
    /// empty string, so an empty code matched and skipped the second factor. An empty or blank code is never a code,
    /// whichever caller sends it.
    /// </summary>
    public override Task<bool> RedeemCodeAsync(ApplicationUser user, string code, CancellationToken cancellationToken)
        => string.IsNullOrWhiteSpace(code) ? Task.FromResult(false) : base.RedeemCodeAsync(user, code, cancellationToken);

    public static string? Protect(IDataProtector protector, string? value)
        => string.IsNullOrEmpty(value) || value.StartsWith(Prefix, StringComparison.Ordinal) ? value : Prefix + protector.Protect(value);

    public static string? Unprotect(IDataProtector protector, string? stored)
        => stored is not null && stored.StartsWith(Prefix, StringComparison.Ordinal) ? protector.Unprotect(stored[Prefix.Length..]) : stored;
}
