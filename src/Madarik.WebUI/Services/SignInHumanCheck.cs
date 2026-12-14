using System.Globalization;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;

namespace Madarik.WebUI.Services;

/// <summary>
/// Whether a sign-in post needs a passed human check, decided on the server from counters only,
/// never from a posted field or a cookie. Either signal turns it on:
/// <list type="bullet">
/// <item>the sign-in attempt counter of the address typed (or of this browser's known-device entry) shows
/// <see cref="AddressThreshold"/> or more failures of its 5 (not yet paused). It counts registered and unknown addresses alike,
/// so whether the check appears says nothing about an account existing;</item>
/// <item>the caller's network (IPv4 address or IPv6 /64, keyed hash) has <see cref="NetworkThreshold"/> failed sign-ins
/// within <see cref="NetworkWindow"/>: one throttle seat per failure, shared across servers with Redis.</item>
/// </list>
/// A store that cannot be reached reads as "not reached" and is logged (the address counter's own outage rule then
/// applies). A passed check never clears or skips a counter.
/// </summary>
public sealed class SignInHumanCheck(
    HumanCheckGate gate,
    ISignInAttemptCounter attempts,
    IRequestThrottle throttle,
    INetworkKeyHasher networkKeys,
    ILogger<SignInHumanCheck> logger)
{
    public const string Action = HumanCheckActions.SignIn;
    public const int AddressThreshold = 3;
    public const int NetworkThreshold = 10;
    public static readonly TimeSpan NetworkWindow = TimeSpan.FromMinutes(15);

    public bool IsEnabled => gate.IsEnabled;

    /// <summary>Both signals are read every time, so the work does not depend on which one is on.</summary>
    public async Task<bool> IsRequiredAsync(SignInAttemptKey key, string network, CancellationToken ct)
    {
        if (!gate.IsEnabled)
            return false;

        var state = await attempts.GetAsync(key, ct);
        if (state is null)
            logger.LogWarning("Sign-in attempt counter unreachable; its human-check signal reads as not reached.");
        var networkReached = await throttle.IsHeldAsync(LastNetworkSeat(network), ct);

        return networkReached || ReachesAddressThreshold(state);
    }

    public Task<HumanCheckOutcome> CheckAsync(HttpContext http, CancellationToken ct) => gate.CheckAsync(http, Action, ct);

    /// <summary>
    /// Counts one failed sign-in for the network (seats fill from the first free one, each for <see cref="NetworkWindow"/>)
    /// and says whether the next post from this page needs the check, given the address counter's state after this one.
    /// </summary>
    public async Task<bool> RecordFailureAsync(SignInAttempts? after, string network, CancellationToken ct)
    {
        if (!gate.IsEnabled)
            return false;

        var prefix = NetworkPrefix(network);
        var networkReached = true; // every seat taken
        for (var seat = 0; seat < NetworkThreshold; seat++)
        {
            if ((await throttle.TryAcquireAsync(Seat(prefix, seat), NetworkWindow, ct)).Acquired)
            {
                networkReached = seat == NetworkThreshold - 1 || await throttle.IsHeldAsync(Seat(prefix, NetworkThreshold - 1), ct);
                break;
            }
        }

        return networkReached || ReachesAddressThreshold(after);
    }

    /// <summary>
    /// A paused address is left out: its posts test no password and are told how long the pause lasts, which a check in
    /// front would only hide. The pause applies to registered and unknown addresses alike.
    /// </summary>
    private static bool ReachesAddressThreshold(SignInAttempts? state)
        => state is { IsLocked: false } s && s.Failures >= AddressThreshold;

    /// <summary>The last seat is taken only once the other nine are: holding it means the threshold was reached.</summary>
    private string LastNetworkSeat(string network) => Seat(NetworkPrefix(network), NetworkThreshold - 1);

    private string NetworkPrefix(string network)
        => "signin-network:" + networkKeys.Hash(string.IsNullOrWhiteSpace(network) ? "unknown" : network.Trim()) + ":";

    private static string Seat(string prefix, int seat) => prefix + seat.ToString(CultureInfo.InvariantCulture);
}
