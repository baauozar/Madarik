using System.Collections.Concurrent;
using Madarik.Application.Common.Interfaces;
using Microsoft.Extensions.Logging;

namespace Madarik.Infrastructure.Security;

/// <summary>
/// Session cutoffs known to this server: the only thing a request reads to decide whether its session has ended.
/// Must be a singleton. With Redis, <see cref="Caching.RedisSessionCutoffSync"/> fills it with the other servers' kicks.
/// A cutoff that changes here raises <see cref="CutoffChanged"/> (the hub registry aborts the matching connections).
/// An entry is kept for the cookie lifetime plus a margin; after that the rotated security stamp has long ended every
/// older session on its own.
/// </summary>
/// <remarks>
/// Cutoffs and session start times are written by the clocks of different servers, which are expected to be
/// synchronised (NTP). A cutoff more than <see cref="FutureTolerance"/> ahead of this server's clock is refused: it
/// would otherwise end every new sign-in of the user until that time.
/// </remarks>
public sealed class SessionCutoffStore(TimeProvider clock, ILogger<SessionCutoffStore> logger)
{
    /// <summary>Cookie lifetime (8 hours, see ConfigureApplicationCookie) plus 10 minutes.</summary>
    public static readonly TimeSpan EntryLifetime = TimeSpan.FromHours(8) + TimeSpan.FromMinutes(10);

    /// <summary>The clock difference between servers that is still accepted.</summary>
    public static readonly TimeSpan FutureTolerance = TimeSpan.FromMinutes(2);

    public static readonly TimeSpan PruneInterval = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<string, SessionCutoff> _cutoffs = new(StringComparer.OrdinalIgnoreCase);
    private long _lastPruneTicks = clock.GetUtcNow().UtcTicks;

    /// <summary>
    /// Raised with the user id and the cutoff now stored, only when it differs from what was known here (the periodic
    /// reload re-applies known cutoffs without raising it). Handlers must be quick and must not throw.
    /// </summary>
    public event Action<string, SessionCutoff>? CutoffChanged;

    public int Count => _cutoffs.Count;

    /// <summary>
    /// Merges the new cutoff with the known one (<see cref="SessionCutoff.Merge"/>). Returns false when the entry is too
    /// old to matter or too far in the future to trust.
    /// </summary>
    public bool Apply(string userId, SessionCutoff cutoff)
    {
        if (string.IsNullOrWhiteSpace(userId) || IsExpired(cutoff))
            return false;

        if (IsTooFarAhead(cutoff))
        {
            logger.LogWarning(
                "Refused a session cutoff for user {UserId} dated {CutoffUtc:O}, more than {Tolerance} ahead of this server's clock.",
                userId, cutoff.CutoffUtc, FutureTolerance);
            return false;
        }

        // The update factory can run more than once under contention; the last run is the one stored.
        SessionCutoff? known = null;
        var stored = _cutoffs.AddOrUpdate(
            userId,
            _ =>
            {
                known = null;
                return cutoff;
            },
            (_, current) =>
            {
                known = current;
                return IsExpired(current) ? cutoff : SessionCutoff.Merge(current, cutoff);
            });

        if (stored != known)
            CutoffChanged?.Invoke(userId, stored);

        PruneOccasionally();
        return true;
    }

    public SessionCutoff? Get(string userId)
    {
        if (string.IsNullOrWhiteSpace(userId) || !_cutoffs.TryGetValue(userId, out var cutoff))
            return null;

        if (!IsExpired(cutoff))
            return cutoff;

        _cutoffs.TryRemove(new KeyValuePair<string, SessionCutoff>(userId, cutoff));
        return null;
    }

    public bool IsExpired(SessionCutoff cutoff) => clock.GetUtcNow() - cutoff.CutoffUtc > EntryLifetime;

    public bool IsTooFarAhead(SessionCutoff cutoff) => cutoff.CutoffUtc - clock.GetUtcNow() > FutureTolerance;

    private void PruneOccasionally()
    {
        var now = clock.GetUtcNow().UtcTicks;
        var last = Interlocked.Read(ref _lastPruneTicks);
        if (now - last < PruneInterval.Ticks || Interlocked.CompareExchange(ref _lastPruneTicks, now, last) != last)
            return;

        foreach (var entry in _cutoffs.Where(e => IsExpired(e.Value)))
            _cutoffs.TryRemove(entry);
    }
}
