using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;

namespace Madarik.Infrastructure.Identity;

/// <summary>
/// The authenticator (TOTP) provider, refusing a code that was already accepted (RFC 6238 section 5.2). Identity accepts
/// a code from two 30-second steps before to two after now, and did not remember used ones: a code seen over a shoulder
/// or captured by a phishing proxy could sign in a second time within those minutes.
/// Used codes are remembered by this server first (<see cref="LocalUsedOneTimeCodes"/>), then in the shared store
/// (<see cref="RedisUsedOneTimeCodes"/> with several servers) with an atomic set-if-absent. If the shared store cannot be
/// reached, the code is still refused a second time on this server; only a replay on another server during that outage
/// can pass. The keys are digests: no log line or store key holds the code.
/// </summary>
public sealed class ReplayProtectedAuthenticatorTokenProvider(
    LocalUsedOneTimeCodes thisServer,
    IUsedOneTimeCodes shared,
    ILogger<ReplayProtectedAuthenticatorTokenProvider> logger) : AuthenticatorTokenProvider<ApplicationUser>
{
    /// <summary>Longer than the 2.5 minutes a code is accepted.</summary>
    public static readonly TimeSpan UsedCodeMemory = TimeSpan.FromMinutes(3);

    /// <summary>The only shape a code is accepted in: exactly six ASCII digits.</summary>
    public const int CodeLength = 6;

    public override async Task<bool> ValidateAsync(string purpose, string token, UserManager<ApplicationUser> manager, ApplicationUser user)
    {
        // The base provider parses the code as a number, so "0123456" or "12345" (for 012345) would match the same step
        // under a different spelling and pass the replay memory once more. Only the one canonical spelling is accepted,
        // and that spelling is the key.
        if (!IsCanonical(token))
            return false;

        // A wrong code is refused before anything is remembered, so failed guesses do not use up a code.
        if (!await base.ValidateAsync(purpose, token, manager, user))
            return false;

        var key = UsedOneTimeCodeKeys.Authenticator(user.Id, token);

        if (!await thisServer.TryClaimAsync(key, UsedCodeMemory))
            return false;
        if (ReferenceEquals(shared, thisServer))
            return true;

        try
        {
            return await shared.TryClaimAsync(key, UsedCodeMemory);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "The shared store of used authenticator codes is unavailable; replays are refused on this server only.");
            return true;
        }
    }

    public static bool IsCanonical(string? token)
        => token is { Length: CodeLength } && token.All(char.IsAsciiDigit);
}
