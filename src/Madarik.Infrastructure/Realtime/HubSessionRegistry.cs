using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Infrastructure.Security;
using Microsoft.AspNetCore.SignalR;

namespace Madarik.Infrastructure.Realtime;

/// <summary>
/// The hub connections open on this server, by user, with the session start time each one carried when it connected.
/// When a session cutoff reaches this server (<see cref="SessionCutoffStore"/>, locally or through Redis) the
/// connections of the ended sessions are aborted here, so a client that ignores the SessionEnded message, or a hub with
/// no client methods for <see cref="RevokedUserHubFilter"/> to refuse, stops receiving at once. Aborting a connection
/// also drops it from every group (an admin who lost the role leaves the admins group). A cutoff that never reaches this
/// server (issued while Redis was down by a server that then restarted) is covered by <see cref="HubSecurityStampSweep"/>,
/// which compares each connection's security stamp with the account's. Must be a singleton.
/// </summary>
public sealed class HubSessionRegistry
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Dictionary<string, HubCallerContext>> _byUser = new(StringComparer.OrdinalIgnoreCase);

    public int Count
    {
        get
        {
            lock (_gate)
                return _byUser.Values.Sum(c => c.Count);
        }
    }

    /// <summary>Every cutoff that changes in <paramref name="cutoffs"/> aborts the matching connections here.</summary>
    public void AbortOnNewCutoffs(SessionCutoffStore cutoffs) => cutoffs.CutoffChanged += (userId, cutoff) => AbortEnded(userId, cutoff);

    public void Add(HubCallerContext connection)
    {
        var userId = connection.UserIdentifier;
        if (string.IsNullOrWhiteSpace(userId))
            return;

        lock (_gate)
        {
            if (!_byUser.TryGetValue(userId, out var connections))
                _byUser[userId] = connections = new Dictionary<string, HubCallerContext>(StringComparer.Ordinal);
            connections[connection.ConnectionId] = connection;
        }
    }

    public void Remove(HubCallerContext connection)
    {
        var userId = connection.UserIdentifier;
        if (string.IsNullOrWhiteSpace(userId))
            return;

        lock (_gate)
        {
            if (_byUser.TryGetValue(userId, out var connections) &&
                connections.Remove(connection.ConnectionId) && connections.Count == 0)
                _byUser.Remove(userId);
        }
    }

    /// <summary>A copy of the open connections by user, for <see cref="HubSecurityStampSweep"/>.</summary>
    public IReadOnlyList<(string UserId, HubCallerContext Connection)> Snapshot()
    {
        lock (_gate)
            return _byUser.SelectMany(u => u.Value.Values.Select(c => (u.Key, c))).ToList();
    }

    /// <summary>Aborts the given connections and forgets them.</summary>
    /// <returns>How many were still registered.</returns>
    public int Abort(IEnumerable<HubCallerContext> stale)
    {
        var aborted = new List<HubCallerContext>();
        lock (_gate)
        {
            foreach (var connection in stale)
            {
                var userId = connection.UserIdentifier;
                if (string.IsNullOrWhiteSpace(userId) || !_byUser.TryGetValue(userId, out var connections) ||
                    !connections.Remove(connection.ConnectionId))
                    continue;
                if (connections.Count == 0)
                    _byUser.Remove(userId);
                aborted.Add(connection);
            }
        }

        foreach (var connection in aborted)
            connection.Abort();
        return aborted.Count;
    }

    /// <summary>The kept session of the cutoff is aborted too (<see cref="SessionCutoff.EndsIgnoringKeep"/>).</summary>
    /// <returns>How many connections were aborted.</returns>
    public int AbortEnded(string userId, SessionCutoff cutoff)
    {
        List<HubCallerContext> ended;
        lock (_gate)
        {
            if (!_byUser.TryGetValue(userId, out var connections))
                return 0;

            ended = connections.Values.Where(c => cutoff.EndsIgnoringKeep(SessionStartClaim.Read(c.User))).ToList();
            foreach (var connection in ended)
                connections.Remove(connection.ConnectionId);
            if (connections.Count == 0)
                _byUser.Remove(userId);
        }

        // Outside the lock: Abort only signals the connection to close.
        foreach (var connection in ended)
            connection.Abort();
        return ended.Count;
    }
}
