using Madarik.Domain.Common;

namespace Madarik.Application.Common.Security;

/// <summary>
/// The keys of <see cref="Interfaces.ISignInAttemptCounter"/>. Each guard has a counter of its own, so one cannot be used
/// up to block another: an anonymous visitor who pauses an address at sign-in does not touch the owner's security page,
/// and wrong second-factor codes are counted per account, whatever network they come from. Every key starts with the
/// name of its kind, and no kind's name starts another's, so a typed address can never spell an account key (an address
/// "second-factor:&lt;id&gt;" is the key "email:second-factor:&lt;id&gt;"). The counter takes only a
/// <see cref="SignInAttemptKey"/>, which only these methods make, and hashes every key, so none appears in the store.
/// </summary>
public static class SignInAttemptKeys
{
    /// <summary>Password attempts for an address someone typed at sign-in, in the spelling the database matches.</summary>
    public static SignInAttemptKey Email(string? typed) => new("email:" + EmailSpelling.Canonical(typed).ToUpperInvariant());

    /// <summary>App and recovery codes at sign-in, after a right password: per account.</summary>
    public static SignInAttemptKey SecondFactor(string userId) => new("second-factor:" + userId);

    /// <summary>Password and code checks on the signed-in user's own security pages (2FA, password, email, deletion).</summary>
    public static SignInAttemptKey SecurityCheck(string userId) => new("security-check:" + userId);

    /// <summary>Password attempts from a browser that holds a known-device cookie for the account.</summary>
    public static SignInAttemptKey KnownDevice(string deviceId) => new("known-device:" + deviceId);
}

/// <summary>A sign-in counter key with its kind written in; made only by <see cref="SignInAttemptKeys"/>.</summary>
public sealed record SignInAttemptKey
{
    internal SignInAttemptKey(string value) => Value = value;

    public string Value { get; }

    // Only the kind: the rest is an address or an account id, which must not reach a log line.
    public override string ToString() => Value[..Value.IndexOf(':', StringComparison.Ordinal)];
}
