namespace Madarik.Infrastructure.HumanCheck;

/// <summary>
/// <c>Security:Turnstile</c>. The site key is public (it is in the page); the secret key is a
/// secret: user secrets in Development, the environment or a mounted secret on a server, never appsettings.json.
/// The check is on when <see cref="Enabled"/> says so, or, when it is not set, when both keys are set. A live deployment
/// refuses to start without both keys unless <c>Enabled=false</c> is set on purpose (checked in WebUI, which knows the
/// environment); the test host leaves it off unless a test turns it on.
/// </summary>
public sealed class TurnstileOptions
{
    public const string SectionName = "Security:Turnstile";

    /// <summary>
    /// Cloudflare's published test secret keys (always passes, always fails, token already spent). Their answers name a
    /// placeholder host and no action, so only with one of them the host and action checks are skipped.
    /// </summary>
    public static readonly IReadOnlySet<string> TestSecretKeys = new HashSet<string>(StringComparer.Ordinal)
    {
        "1x0000000000000000000000000000000AA",
        "2x0000000000000000000000000000000AA",
        "3x0000000000000000000000000000000AA"
    };

    public string? SiteKey { get; set; }

    public string? SecretKey { get; set; }

    public bool? Enabled { get; set; }

    public HumanCheckOutagePolicy OnOutage { get; set; } = HumanCheckOutagePolicy.Allow;

    public bool HasKeys => !string.IsNullOrWhiteSpace(SiteKey) && !string.IsNullOrWhiteSpace(SecretKey);

    /// <summary>Whether forms are checked: an explicit setting wins, otherwise the presence of both keys.</summary>
    public bool IsOn => (Enabled ?? HasKeys) && HasKeys;

    /// <summary>The secret is one of Cloudflare's test secrets: the verifier then skips the host and action checks.</summary>
    public bool UsesTestKeys => SecretKey is not null && TestSecretKeys.Contains(SecretKey);

    /// <summary>
    /// Either key is one of Cloudflare's published test keys (a digit 1 to 3, "x", zeros, two capital letters; real keys
    /// start with "0x4"). A live deployment refuses to start with one: a test secret passes every token, a test site key
    /// gives every visitor a dummy token.
    /// </summary>
    public bool UsesAnyTestKey => UsesTestKeys || IsTestKeyShape(SiteKey) || IsTestKeyShape(SecretKey);

    private static bool IsTestKeyShape(string? key)
        => key is { Length: > 4 }
           && key[0] is >= '1' and <= '3'
           && key[1] == 'x'
           && key.AsSpan(2, key.Length - 4).IndexOfAnyExcept('0') < 0
           && char.IsAsciiLetterUpper(key[^2])
           && char.IsAsciiLetterUpper(key[^1]);
}

/// <summary>What a checked form gets when the verifier cannot be reached (a refusal is never an outage).</summary>
public enum HumanCheckOutagePolicy
{
    /// <summary>The post goes on unchecked, logged, with an activity row at most every 5 minutes (fail open).</summary>
    Allow,

    /// <summary>The post is refused with "try again shortly".</summary>
    Refuse
}
