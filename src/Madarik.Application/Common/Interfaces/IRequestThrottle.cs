namespace Madarik.Application.Common.Interfaces;

/// <summary>
/// "Once per time window" for a given key (duplicate request prevention, lesson completion limit, chat message limit).
/// There used to be three different copies using static in-memory dictionaries: lost on restart and not shared between servers.
/// The implementation sits on IDistributedCache (memory by default) or on Redis itself when configured, where a reservation
/// is one atomic set-if-absent, so two servers can never both take the same key.
/// </summary>
public interface IRequestThrottle
{
    /// <summary>
    /// Reserves the key for the given duration. If it is already reserved, returns Acquired=false with the remaining time.
    /// A nuisance limit: when the store cannot be reached the request is allowed.
    /// </summary>
    Task<ThrottleResult> TryAcquireAsync(string key, TimeSpan window, CancellationToken ct = default);

    /// <summary>
    /// The same reservation used as a lock around a read-then-write rule (one quiz grading, one project submission, one
    /// checkout at a time). Refused when the store cannot be reached: allowing it would let parallel requests through
    /// exactly while the guard is blind. Release it with the returned <see cref="ThrottleResult.Holder"/>.
    /// </summary>
    Task<ThrottleResult> TryLockAsync(string key, TimeSpan window, CancellationToken ct = default)
        => TryAcquireAsync(key, window, ct);

    /// <summary>
    /// Releases the key early (for example when the request fails, so the user can retry). With a holder, only that
    /// holder's reservation is removed: a lock that outlived its window and was taken by another request stays.
    /// </summary>
    Task ReleaseAsync(string key, CancellationToken ct = default);

    /// <inheritdoc cref="ReleaseAsync(string, CancellationToken)"/>
    Task ReleaseAsync(string key, string? holder, CancellationToken ct = default)
        => ReleaseAsync(key, ct);

    /// <summary>
    /// Whether the key is reserved right now, without reserving it (a counter built from seats asks whether its last seat
    /// is taken). A nuisance read: false when the store cannot be reached. Every store must answer it itself (no default),
    /// so a new store cannot silently read every seat as free.
    /// </summary>
    Task<bool> IsHeldAsync(string key, CancellationToken ct = default);
}

public readonly record struct ThrottleResult(bool Acquired, TimeSpan RetryAfter)
{
    public int RetryAfterSeconds => (int)Math.Ceiling(RetryAfter.TotalSeconds);

    /// <summary>Who holds the reservation this call took (null when refused, or for a store that does not track it).</summary>
    public string? Holder { get; init; }
}
