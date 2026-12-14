namespace Madarik.Application.Common.Interfaces;

/// <summary>
/// Checks the token a human-check widget put in a form (Cloudflare Turnstile behind it, in Infrastructure). The answer
/// tells a refusal apart from an outage: only an outage may be let through by the site's outage policy, never a refusal
///.
/// </summary>
public interface IHumanCheckVerifier
{
    /// <summary>Verifies one posted token for the form it was rendered with.</summary>
    /// <param name="token">The token posted with the form; null or empty is refused without a call.</param>
    /// <param name="expectedAction">The action the form was rendered with; a token solved for another form is refused.</param>
    Task<HumanCheckOutcome> VerifyAsync(string? token, string expectedAction, CancellationToken ct = default);
}

public enum HumanCheckOutcome
{
    /// <summary>The check was solved for this form and this site.</summary>
    Passed,

    /// <summary>No token, a wrong, expired, reused or foreign token, or a key the verifier refused.</summary>
    Refused,

    /// <summary>The verifier could not be reached or failed on its side (timeout, connection failure, 5xx, internal error).</summary>
    Unavailable
}
