using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Infrastructure.Security;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Madarik.Infrastructure.Caching;

/// <summary>
/// Several servers. Session radar: one key per user with a 60-minute TTL (email and IP do not linger) plus a sorted set
/// by last activity. Session cutoffs: every request reads only this server's <see cref="SessionCutoffStore"/> (no
/// Redis call per request). A kick is applied locally first, then written to a hash and published so the other servers
/// apply it at once; <see cref="RedisSessionCutoffSync"/> receives those messages and reloads the hash.
/// If Redis is unreachable every call fails open and logs (no 500, the caller's audit row is still written): the local
/// cutoff still applies here, the cutoff is kept and shared when the connection is restored, and meanwhile the rotated
/// security stamp signs the user out everywhere within 2 minutes: page requests through the cookie validation interval,
/// open hub connections through <see cref="Realtime.HubSecurityStampSweep"/>. That also covers a cutoff lost because this
/// server restarted before Redis returned.
/// </summary>
public sealed class RedisActiveUserSessionTracker : IActiveUserSessionTracker
{
    private const string Prefix = "madarik:sessions:";

    /// <summary>userId (lower case) to "ticks|Reason".</summary>
    public static readonly RedisKey CutoffsKey = Prefix + "cutoffs";

    /// <summary>"userId|ticks|Reason". The connection's channel prefix makes it madarik:sessions:cutoff.</summary>
    public static readonly RedisChannel CutoffChannel = RedisChannel.Literal("sessions:cutoff");

    private static readonly RedisKey Index = Prefix + "index";
    private static readonly TimeSpan SessionLifetime = TimeSpan.FromMinutes(60);

    private readonly IConnectionMultiplexer _redis;
    private readonly SessionCutoffStore _cutoffs;
    private readonly TimeProvider _clock;
    private readonly ILogger<RedisActiveUserSessionTracker> _logger;

    /// <summary>Cutoffs written while Redis was unreachable, by user id (lower case), shared when it returns.</summary>
    private readonly ConcurrentDictionary<string, SessionCutoff> _unshared = new(StringComparer.Ordinal);

    /// <remarks>A singleton: it listens for the restored connection for the life of the site.</remarks>
    public RedisActiveUserSessionTracker(
        IConnectionMultiplexer redis,
        SessionCutoffStore cutoffs,
        TimeProvider clock,
        ILogger<RedisActiveUserSessionTracker> logger)
    {
        _redis = redis;
        _cutoffs = cutoffs;
        _clock = clock;
        _logger = logger;
        redis.ConnectionRestored += OnConnectionRestored;
    }

    private static RedisKey SessionKey(string userId) => Prefix + "user:" + userId.ToLowerInvariant();

    public void RecordActivity(string userId, string userEmail, string roleBadge, string ipAddress, string path, string userAgent)
    {
        if (string.IsNullOrWhiteSpace(userId))
            return;

        var shortUa = UserAgentSummary.Describe(userAgent);
        var now = _clock.GetUtcNow().UtcDateTime;
        var json = JsonSerializer.Serialize(new ActiveUserSessionDto(userId, userEmail, roleBadge, ipAddress, path, shortUa, now));

        try
        {
            var db = _redis.GetDatabase();
            // Fire and forget: the request never waits on the radar.
            db.StringSet(SessionKey(userId), json, SessionLifetime, flags: CommandFlags.FireAndForget);
            db.SortedSetAdd(Index, userId.ToLowerInvariant(), now.Ticks, CommandFlags.FireAndForget);
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException)
        {
            _logger.LogWarning(ex, "Redis unavailable: session activity not recorded.");
        }
    }

    public IReadOnlyList<ActiveUserSessionDto> GetActiveSessions(int withinMinutes = 30)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var cutoff = now.AddMinutes(-Math.Abs(withinMinutes));

        try
        {
            var db = _redis.GetDatabase();
            db.SortedSetRemoveRangeByScore(Index, double.NegativeInfinity, now.Subtract(SessionLifetime).Ticks);
            var ids = db.SortedSetRangeByScore(Index, cutoff.Ticks, double.PositiveInfinity, order: Order.Descending);
            if (ids.Length == 0)
                return [];

            var values = db.StringGet([.. ids.Select(id => SessionKey(id.ToString()))]);
            return values
                .Where(v => v.HasValue)
                .Select(v => JsonSerializer.Deserialize<ActiveUserSessionDto>(v.ToString()))
                .OfType<ActiveUserSessionDto>()
                .Where(s => s.LastActivityUtc >= cutoff)
                .OrderByDescending(s => s.LastActivityUtc)
                .ToList();
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException)
        {
            // The radar is informational: an empty list beats a 500 on the admin dashboard.
            _logger.LogWarning(ex, "Redis unavailable: active session list is empty.");
            return [];
        }
    }

    public void EndSessionsStartedBefore(string userId, DateTimeOffset cutoffUtc, SessionEndReason reason, DateTimeOffset? keepSessionStartedAt = null)
    {
        if (string.IsNullOrWhiteSpace(userId))
            return;

        // Local first: this server enforces the kick even if Redis is down. What is shared is the merged result, so the
        // hash (one value per user, overwritten) never carries a kept session that a kick known here already ended.
        var requested = new SessionCutoff(cutoffUtc, reason, keepSessionStartedAt);
        _cutoffs.Apply(userId, requested);
        var cutoff = _cutoffs.Get(userId) ?? requested;

        var id = userId.ToLowerInvariant();
        if (Share(id, cutoff, dropRadarEntry: keepSessionStartedAt is null) is { } shared)
        {
            // Another server may have stored a later cutoff meanwhile: the merged value applies here too.
            _cutoffs.Apply(userId, shared);
        }
        else
        {
            // The lock or role change is already saved and its audit row must still be written. The cutoff is shared as
            // soon as the connection comes back; until then (or for good, if this process stops first) the rotated security
            // stamp signs the user out within 2 minutes, hub connections included (HubSecurityStampSweep).
            _unshared.AddOrUpdate(id, cutoff, (_, known) => SessionCutoff.Merge(known, cutoff));
            _logger.LogError("Redis unavailable: the session cutoff of user {UserId} is shared with the other servers when Redis returns.", userId);
        }
    }

    public SessionCutoff? GetCutoff(string userId) => _cutoffs.Get(userId);

    private void OnConnectionRestored(object? sender, ConnectionFailedEventArgs e) => ShareUnsharedCutoffs();

    /// <summary>
    /// Shares the cutoffs written while Redis was unreachable. Runs when the connection is restored, and before every
    /// reload of <see cref="RedisSessionCutoffSync"/> (every 60 s): a share that failed again right after the reconnect
    /// (a flapping connection) is retried instead of waiting for the next reconnect. Nothing to do: no Redis call.
    /// </summary>
    internal void ShareUnsharedCutoffs()
    {
        if (_unshared.IsEmpty)
            return;

        foreach (var (id, cutoff) in _unshared)
        {
            if (_cutoffs.IsExpired(cutoff))
            {
                _unshared.TryRemove(new KeyValuePair<string, SessionCutoff>(id, cutoff));
                continue;
            }

            if (Share(id, cutoff, dropRadarEntry: false) is { } shared)
            {
                _cutoffs.Apply(id, shared);
                _unshared.TryRemove(new KeyValuePair<string, SessionCutoff>(id, cutoff));
            }
        }
    }

    /// <summary>Merges the cutoff into the shared hash and publishes the merged value. Null when Redis is unreachable.</summary>
    private SessionCutoff? Share(string id, SessionCutoff cutoff, bool dropRadarEntry)
    {
        if (!_redis.IsConnected)
            return null;

        try
        {
            var db = _redis.GetDatabase();
            if (dropRadarEntry)
            {
                db.KeyDelete(SessionKey(id), CommandFlags.FireAndForget);
                db.SortedSetRemove(Index, id, CommandFlags.FireAndForget);
            }
            var merged = MergeIntoHash(db, CutoffsKey, id, cutoff);
            _redis.GetSubscriber().Publish(CutoffChannel, FormatMessage(id, merged), CommandFlags.FireAndForget);
            return merged;
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException)
        {
            _logger.LogWarning(ex, "Redis unavailable: could not share a session cutoff.");
            return null;
        }
    }

    /// <summary>
    /// <see cref="SessionCutoff.Merge"/> run inside Redis, so reading the stored value, merging and writing it back is one
    /// step: two servers sharing cutoffs of the same user at once can no longer overwrite the later one with the earlier.
    /// Ticks are compared as decimal strings (length, then text): Lua numbers are doubles and lose precision at 18 digits.
    /// A stored value that does not parse is replaced. Returns the merged value.
    /// </summary>
    internal const string MergeScript = """
        local function parse(v)
          if not v then return nil end
          local t, r, k = string.match(v, '^(%d+)|(%a+)|(%d+)$')
          if t then return { t = t, r = r, k = k } end
          t, r = string.match(v, '^(%d+)|(%a+)$')
          if t then return { t = t, r = r } end
          return nil
        end
        local function lt(a, b)
          if #a ~= #b then return #a < #b end
          return a < b
        end
        local incoming = parse(ARGV[2])
        if not incoming then return redis.error_reply('malformed session cutoff') end
        local merged = incoming
        local known = parse(redis.call('HGET', KEYS[1], ARGV[1]))
        if known then
          local later, earlier = known, incoming
          if lt(known.t, incoming.t) then later, earlier = incoming, known end
          merged = later
          if later.k then
            local ended
            if later.k == '0' then
              ended = earlier.k ~= '0'
            else
              ended = lt(later.k, earlier.t) and later.k ~= earlier.k
            end
            if ended then merged = { t = later.t, r = later.r } end
          end
        end
        local value = merged.t .. '|' .. merged.r
        if merged.k then value = value .. '|' .. merged.k end
        redis.call('HSET', KEYS[1], ARGV[1], value)
        return value
        """;

    internal static SessionCutoff MergeIntoHash(IDatabase db, RedisKey hashKey, string id, SessionCutoff cutoff)
    {
        var stored = db.ScriptEvaluate(MergeScript, [hashKey], [id, FormatValue(cutoff)]).ToString();
        // The script only writes values it parsed, so this falls back only if Redis returned something unexpected.
        return ParseValue(stored) ?? cutoff;
    }

    /// <summary>"ticks|Reason", or "ticks|Reason|keptSessionStartTicks".</summary>
    internal static string FormatValue(SessionCutoff cutoff)
        => cutoff.CutoffUtc.UtcTicks.ToString(CultureInfo.InvariantCulture) + "|" + cutoff.Reason +
           (cutoff.KeepSessionStartedAt is { } keep ? "|" + keep.UtcTicks.ToString(CultureInfo.InvariantCulture) : string.Empty);

    internal static string FormatMessage(string userId, SessionCutoff cutoff) => userId + "|" + FormatValue(cutoff);

    internal static SessionCutoff? ParseValue(string? value)
    {
        var parts = value?.Split('|');
        if (parts is not { Length: 2 or 3 } ||
            ParseTicks(parts[0]) is not { } cutoffUtc ||
            !parts[1].All(char.IsAsciiLetter) ||
            !Enum.TryParse<SessionEndReason>(parts[1], out var reason))
            return null;

        DateTimeOffset? keep = null;
        if (parts.Length == 3)
        {
            if (ParseTicks(parts[2]) is not { } kept)
                return null;
            keep = kept;
        }

        return new SessionCutoff(cutoffUtc, reason, keep);
    }

    private static DateTimeOffset? ParseTicks(string text)
        => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks) &&
           ticks >= DateTime.MinValue.Ticks && ticks <= DateTime.MaxValue.Ticks
            ? new DateTimeOffset(ticks, TimeSpan.Zero)
            : null;

    internal static (string UserId, SessionCutoff Cutoff)? ParseMessage(string? message)
    {
        var split = message?.IndexOf('|') ?? -1;
        if (split <= 0)
            return null;

        return ParseValue(message![(split + 1)..]) is { } cutoff ? (message[..split], cutoff) : null;
    }
}
