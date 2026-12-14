using Madarik.Application.Common.Security;

namespace Madarik.Application.Common.Interfaces;

/// <summary>
/// Wrong sign-in attempts per email, for every email typed (registered or not), so the sign-in page can say how many
/// attempts are left and how long the pause lasts without telling a registered email from an unknown one. A window
/// starts at the first wrong attempt and lasts <see cref="Window"/>; the <see cref="MaxAttempts"/>-th wrong attempt
/// pauses that email for <see cref="Lockout"/>. Keys come from <see cref="SignInAttemptKeys"/> (each names its kind);
/// the store holds a keyed hash of the key, never the address itself.
/// <para>
/// A password is tested only after <see cref="TryReserveAsync"/> granted it a seat: the seat is counted before the hash
/// is checked, in one atomic step, so a burst of parallel posts cannot all read "not paused" and get their passwords
/// tested. A seat that turned out not to be a wrong password (a right one that still needs the second factor) is given
/// back with <see cref="ReleaseReservationAsync"/>. Identity's own lockout stays a second lock, but it is not exact
/// under concurrency (parallel failures conflict on the concurrency stamp), so this counter is the one that limits.
/// </para>
/// </summary>
public interface ISignInAttemptCounter
{
    const int MaxAttempts = 5;
    static readonly TimeSpan Window = TimeSpan.FromMinutes(15);
    static readonly TimeSpan Lockout = TimeSpan.FromMinutes(15);

    /// <summary>The current state, without counting anything; null when the store cannot be reached.</summary>
    Task<SignInAttempts?> GetAsync(SignInAttemptKey key, CancellationToken ct = default);

    /// <summary>
    /// Counts one attempt before its password is tested. Refused (Granted=false) while the email is paused; the
    /// <see cref="MaxAttempts"/>-th granted seat starts the pause. When the store cannot be reached the seat is granted
    /// with no state (Identity's lockout still protects every account).
    /// </summary>
    Task<SignInReservation> TryReserveAsync(SignInAttemptKey key, CancellationToken ct = default);

    /// <summary>Gives back one seat that was not a wrong attempt, lifting a pause that seat had started.</summary>
    Task ReleaseReservationAsync(SignInAttemptKey key, CancellationToken ct = default);

    /// <summary>Counts one wrong attempt that had no seat (a wrong second-factor code) and returns the state after it.</summary>
    Task<SignInAttempts> RecordFailureAsync(SignInAttemptKey key, CancellationToken ct = default);

    /// <summary>Forgets the attempts (a completed sign-in).</summary>
    Task ResetAsync(SignInAttemptKey key, CancellationToken ct = default);
}

/// <param name="Granted">Whether the password may be tested.</param>
/// <param name="State">The state after the seat was counted; null when the store could not be reached.</param>
public readonly record struct SignInReservation(bool Granted, SignInAttempts? State)
{
    /// <summary>This seat is the first attempt of a new window.</summary>
    public bool StartsWindow => Granted && State is { Failures: 1 };
}

/// <param name="Failures">Wrong attempts in the current window (0 when there is none).</param>
/// <param name="LockedFor">How long the pause still lasts; null when sign-in is open.</param>
public readonly record struct SignInAttempts(int Failures, TimeSpan? LockedFor)
{
    public bool IsLocked => LockedFor is { } left && left > TimeSpan.Zero;

    public int Remaining => Math.Max(0, ISignInAttemptCounter.MaxAttempts - Failures);

    /// <summary>No wrong attempt is on record: a new window starts with the next one.</summary>
    public bool IsFresh => Failures == 0 && !IsLocked;
}
