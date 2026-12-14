using System.Text.RegularExpressions;
using FluentValidation;
using Madarik.Domain.Common;

namespace Madarik.Application.Common.Validators;

/// <summary>Shared rules for user-supplied emails, image paths and person names.</summary>
public static partial class ContentRules
{
    // FluentValidation's EmailAddress() only checks for a single "@", so "a?cc=x%40evil.com&body=...&x=@evil.com" passed and
    // became extra mailto: parameters in the admin's Reply link. Local part: no spaces or URL/HTML metacharacters;
    // domain: labels plus a TLD.
    [GeneratedRegex(@"^[^\s@?&=#%/\\<>""'():;,]+@[A-Za-z0-9](?:[A-Za-z0-9-]*[A-Za-z0-9])?(?:\.[A-Za-z0-9](?:[A-Za-z0-9-]*[A-Za-z0-9])?)*\.[A-Za-z]{2,}$")]
    private static partial Regex StrictEmailRx();

    public static bool IsStrictEmail(string? value) => !string.IsNullOrWhiteSpace(value) && StrictEmailRx().IsMatch(value.Trim());

    public static IRuleBuilderOptions<T, string> StrictEmail<T>(this IRuleBuilder<T, string> rule)
        => rule.Must(IsStrictEmail).WithText("Val_Email", "Please enter a valid email address.");

    /// <summary>
    /// Images must come from this site ("/img/...", "/uploads/..."): the CSP only allows same-origin images, and an external
    /// URL would let an instructor or editor track every visitor's IP and visit time.
    /// "//host" and "/\host" are other sites to a browser, so they are rejected too.
    /// </summary>
    public static bool IsSiteRelativeImage(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var v = value.Trim();
        return v.Length <= 500 && v[0] == '/' && (v.Length == 1 || (v[1] != '/' && v[1] != '\\')) &&
               !v.Contains('\\') && !v.Any(char.IsWhiteSpace);
    }

    /// <summary>
    /// A file on the uploads disk. Such a path only becomes a course cover through an upload in the same request: a typed
    /// one could point at another instructor's file, which the next cover change would then delete.
    /// </summary>
    public static bool IsUploadedFilePath(string? value)
        => !string.IsNullOrWhiteSpace(value) && value.Trim().StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase);

    public static IRuleBuilderOptions<T, string> SiteRelativeImageUrl<T>(this IRuleBuilder<T, string> rule)
        => rule.Must(IsSiteRelativeImage).WithText("Val_SiteImage", "Image must be a path on this site, for example /img/... or /uploads/....");

    /// <summary>
    /// The characters of <see cref="DirectionControls"/> (SEC-17). A name holding one could reverse or move the text after
    /// it wherever the name is shown. Refused rather than stripped, so the saved name is always what the person typed.
    /// </summary>
    public static bool HasNoBidiControls(string? value) => value is null || !value.Any(IsRefusedDirectionChar);

    /// <summary>The same characters removed, for names saved before the rule existed (PersonNameBidiCleanup).</summary>
    public static string WithoutBidiControls(string value) => string.Concat(value.Where(c => !IsRefusedDirectionChar(c)));

    /// <summary>
    /// A short fingerprint of the refused character set, derived from <see cref="IsRefusedDirectionChar"/> itself so it changes
    /// whenever the set does and cannot be forgotten. PersonNameBidiCleanup keys its run marker on it: a database that
    /// finished a run for an older set runs once more, and never again until the set changes.
    /// </summary>
    public static readonly string BidiControlSetVersion = ComputeBidiControlSetVersion();

    private static string ComputeBidiControlSetVersion()
    {
        var bytes = new List<byte>();
        for (var code = 0; code <= char.MaxValue; code++)
        {
            if (!IsRefusedDirectionChar((char)code))
                continue;
            bytes.Add((byte)(code >> 8));
            bytes.Add((byte)code);
        }

        return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes.ToArray()), 0, 4);
    }

    private static bool IsRefusedDirectionChar(char c) => DirectionControls.IsRefused(c);

    public static IRuleBuilderOptions<T, string> PersonName<T>(this IRuleBuilder<T, string> rule)
        => rule.Must(HasNoBidiControls).WithText("Val_NameBidiControls", "The name holds hidden characters that change the text direction. Remove them and type the name again.");

    /// <summary>The same refusal for plain text shown beside a name (an instructor's title and bios).</summary>
    public static IRuleBuilderOptions<T, string> NoBidiControls<T>(this IRuleBuilder<T, string> rule)
        => rule.Must(HasNoBidiControls).WithText("Val_TextBidiControls", "The text holds hidden characters that change its direction. Remove them and type it again.");
}
