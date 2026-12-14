using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Madarik.Infrastructure.Persistence.Encryption;

/// <summary>
/// Encryption at rest of personal data columns (phone numbers, contact message text) with the Data Protection keys.
/// The stored value starts with "pd1:"; old unencrypted values are read as they are, and SensitiveDataProtectionUpgrade encrypts them at startup.
/// An encrypted column cannot be searched (every encryption gives a different result), so only what is never filtered on is encrypted.
/// The protection is real only when the keys themselves are encrypted with a certificate (DataProtection:CertificatePath): the keys are in the same database.
/// </summary>
public static class ProtectedPersonalData
{
    public const string Prefix = "pd1:";
    public const string Purpose = "Madarik.PersonalData.Columns.v1";

    /// <summary>
    /// Every non-empty value is encrypted, even if it starts with the prefix: user text is not trusted to be encrypted
    /// (a contact message that starts with "pd1:" used to be stored in plain text and then break the admin pages when decrypted).
    /// </summary>
    public static string Protect(IDataProtector protector, string value)
        => string.IsNullOrEmpty(value) ? value : Prefix + protector.Protect(value);

    /// <summary>
    /// A value with no prefix is an old row from before encryption. A value with the prefix that cannot be decrypted (an old row where the user typed the prefix)
    /// is shown as it was stored instead of breaking the page.
    /// </summary>
    public static string Unprotect(IDataProtector protector, string stored)
    {
        if (!stored.StartsWith(Prefix, StringComparison.Ordinal))
            return stored;
        try
        {
            return protector.Unprotect(stored[Prefix.Length..]);
        }
        catch (CryptographicException)
        {
            return stored;
        }
    }

    public static ValueConverter<string, string> Converter(IDataProtector protector)
        => new(v => Protect(protector, v), v => Unprotect(protector, v));
}
