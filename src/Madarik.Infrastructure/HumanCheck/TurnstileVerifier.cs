using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Madarik.Infrastructure.HumanCheck;

/// <summary>
/// Cloudflare Turnstile's server-side check. One attempt, a short timeout, no redirects. This is
/// the one place where "refused" and "unavailable" are told apart, and only the listed outage signals count as
/// unavailable: a timeout, a connection failure, an HTTP 5xx or Cloudflare's own <c>internal-error</c>. Everything
/// else (no token, <c>success: false</c>, another host or action, a reused token, a wrong secret, an answer that cannot be
/// read) is a refusal, so the fail-open outage policy can never become a way around the check. Neither the token nor the
/// secret is ever logged.
/// </summary>
public sealed class TurnstileVerifier(
    HttpClient http,
    IOptions<TurnstileOptions> options,
    IOptions<AppOptions> app,
    IRequestThrottle throttle,
    IRepeatedPostKeyHasher keys,
    HumanCheckHealth health,
    TimeProvider clock,
    ILogger<TurnstileVerifier> logger) : IHumanCheckVerifier
{
    public static readonly Uri SiteVerifyUrl = new("https://challenges.cloudflare.com/turnstile/v0/siteverify");
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    /// <summary>Cloudflare's own limit; a longer value is refused unread.</summary>
    public const int MaxTokenLength = 2048;

    /// <summary>A token lives 5 minutes at Cloudflare; a second use within that time is refused here without a call.</summary>
    public static readonly TimeSpan SingleUseWindow = TimeSpan.FromSeconds(300);

    public async Task<HumanCheckOutcome> VerifyAsync(string? token, string expectedAction, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > MaxTokenLength)
            return HumanCheckOutcome.Refused;

        var settings = options.Value;
        if (string.IsNullOrWhiteSpace(settings.SecretKey))
        {
            logger.LogError("Human check asked to verify a token without Security:Turnstile:SecretKey; refused.");
            return HumanCheckOutcome.Refused;
        }

        // Single use on our side too: a keyed hash of the token (never the token) holds a seat for the token's lifetime.
        // While the store is down the seat is granted and Cloudflare's own single-use rule still applies.
        if (!(await throttle.TryAcquireAsync(TokenSeat(token), SingleUseWindow, ct)).Acquired)
        {
            logger.LogInformation("Human check token posted a second time; refused.");
            return HumanCheckOutcome.Refused;
        }

        SiteVerifyAnswer? answer;
        try
        {
            using var form = new FormUrlEncodedContent(
            [
                new("secret", settings.SecretKey),
                new("response", token),
                new("idempotency_key", Guid.NewGuid().ToString("D"))
            ]);
            using var response = await http.PostAsync(SiteVerifyUrl, form, ct);
            if ((int)response.StatusCode >= 500)
                return Unavailable($"HTTP {(int)response.StatusCode}");
            if (response.StatusCode != HttpStatusCode.OK)
            {
                logger.LogError("Human check verification answered HTTP {Status}; refused.", (int)response.StatusCode);
                return HumanCheckOutcome.Refused;
            }

            answer = await ReadAnswerAsync(response, ct);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Unavailable("timeout");
        }
        catch (HttpRequestException ex)
        {
            return Unavailable(ex.HttpRequestError.ToString());
        }
        catch (JsonException)
        {
            logger.LogError("Human check verification answer could not be read; refused.");
            return HumanCheckOutcome.Refused;
        }

        return Judge(answer, expectedAction, settings);
    }

    private HumanCheckOutcome Judge(SiteVerifyAnswer? answer, string expectedAction, TurnstileOptions settings)
    {
        if (answer is null)
        {
            logger.LogError("Human check verification answer was empty; refused.");
            return HumanCheckOutcome.Refused;
        }

        var errors = answer.ErrorCodes ?? [];
        if (!answer.Success)
        {
            if (errors.Contains("internal-error", StringComparer.Ordinal))
                return Unavailable("internal-error");

            if (errors.Any(e => e is "invalid-input-secret" or "missing-input-secret"))
            {
                // Not an outage: every checked form is refused until the key is fixed.
                logger.LogError("Cloudflare refused Security:Turnstile:SecretKey ({Errors}); every checked form is refused.", string.Join(",", errors));
                health.SecretRefused(clock.GetUtcNow());
                return HumanCheckOutcome.Refused;
            }

            health.Answered();
            logger.LogInformation("Human check refused by Cloudflare ({Errors}).", string.Join(",", errors));
            return HumanCheckOutcome.Refused;
        }

        health.Answered();
        if (settings.UsesTestKeys)
            return HumanCheckOutcome.Passed;

        if (!string.Equals(answer.Action, expectedAction, StringComparison.Ordinal))
        {
            logger.LogWarning("Human check token was solved for another form ({Action}, expected {Expected}); refused.", answer.Action, expectedAction);
            return HumanCheckOutcome.Refused;
        }

        if (!IsOurHost(answer.Hostname))
        {
            logger.LogWarning("Human check token was solved on another host ({Host}); refused.", answer.Hostname);
            return HumanCheckOutcome.Refused;
        }

        return HumanCheckOutcome.Passed;
    }

    private bool IsOurHost(string? hostname)
    {
        if (string.IsNullOrWhiteSpace(hostname) || !Uri.TryCreate(app.Value.PublicBaseUrl, UriKind.Absolute, out var site))
            return false;
        return string.Equals(hostname, site.IdnHost, StringComparison.OrdinalIgnoreCase)
            || string.Equals(hostname, site.Host, StringComparison.OrdinalIgnoreCase);
    }

    private HumanCheckOutcome Unavailable(string reason)
    {
        health.Unreachable(clock.GetUtcNow());
        logger.LogWarning("Human check verification unavailable ({Reason}).", reason);
        return HumanCheckOutcome.Unavailable;
    }

    private string TokenSeat(string token) => "human-check-token:" + keys.Hash("human-check-token:" + token);

    private static async Task<SiteVerifyAnswer?> ReadAnswerAsync(HttpResponseMessage response, CancellationToken ct)
    {
        await using var body = await response.Content.ReadAsStreamAsync(ct);
        return await JsonSerializer.DeserializeAsync<SiteVerifyAnswer>(body, cancellationToken: ct);
    }

    private sealed record SiteVerifyAnswer(
        [property: JsonPropertyName("success")] bool Success,
        [property: JsonPropertyName("error-codes")] string[]? ErrorCodes,
        [property: JsonPropertyName("hostname")] string? Hostname,
        [property: JsonPropertyName("action")] string? Action);
}
