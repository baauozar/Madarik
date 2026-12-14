using Madarik.Application.Common.Interfaces;
using Madarik.Infrastructure.Caching;
using Madarik.IntegrationTests.TestDoubles;
using StackExchange.Redis;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// Two servers sharing cutoffs of the same user at once used to overwrite the shared hash (last write wins), so an
/// earlier cutoff written second could erase a later one. The merge now runs in Redis as one script; it must give the
/// same result as <see cref="SessionCutoff.Merge"/>, which every server applies locally.
/// </summary>
public sealed class SessionCutoffMergeTests
{
    private static readonly DateTimeOffset T = new(TestClock.NowUtc, TimeSpan.Zero);

    /// <summary>(known, incoming): later wins, equal keeps known, a kept session already ended by the earlier cutoff is dropped.</summary>
    public static TheoryData<SessionCutoff, SessionCutoff> Cases => new()
    {
        { new(T.AddMinutes(5), SessionEndReason.Locked), new(T, SessionEndReason.RolesChanged) },                    // earlier arrives second
        { new(T, SessionEndReason.RolesChanged), new(T.AddMinutes(5), SessionEndReason.Locked) },                    // later arrives second
        { new(T, SessionEndReason.Locked), new(T, SessionEndReason.Deleted) },                                       // equal: known stays
        { new(T, SessionEndReason.Locked), new(T.AddMinutes(1), SessionEndReason.SignedOutEverywhere, T.AddMinutes(-1)) },   // kept session ended by the kick
        { new(T, SessionEndReason.Locked), new(T.AddMinutes(1), SessionEndReason.SignedOutEverywhere, T.AddSeconds(30)) },   // kept session started after the kick
        { new(T, SessionEndReason.Locked), new(T.AddMinutes(1), SessionEndReason.SignedOutEverywhere, SessionCutoff.LegacySessionStart) },
        { new(T, SessionEndReason.SignedOutEverywhere, SessionCutoff.LegacySessionStart), new(T.AddMinutes(1), SessionEndReason.SignedOutEverywhere, SessionCutoff.LegacySessionStart) },
        { new(T, SessionEndReason.SignedOutEverywhere, T.AddMinutes(-2)), new(T.AddMinutes(1), SessionEndReason.SignedOutEverywhere, T.AddMinutes(-2)) },   // same kept session both times
    };

    [Fact]
    public void Merge_TheLaterCutoffWins_WhicheverArrivesFirst()
    {
        var early = new SessionCutoff(T, SessionEndReason.RolesChanged);
        var late = new SessionCutoff(T.AddMinutes(5), SessionEndReason.Locked);

        Assert.Equal(late, SessionCutoff.Merge(early, late));
        Assert.Equal(late, SessionCutoff.Merge(late, early));
    }

    [Fact]
    public void Merge_EqualTimes_KeepTheKnownCutoff()
    {
        var known = new SessionCutoff(T, SessionEndReason.Locked);
        Assert.Same(known, SessionCutoff.Merge(known, new SessionCutoff(T, SessionEndReason.Deleted)));
    }

    [Fact]
    public void Merge_ALaterSignOutEverywhere_DoesNotRescueASessionAnEarlierKickEnded()
    {
        var kick = new SessionCutoff(T, SessionEndReason.Locked);
        var signOut = new SessionCutoff(T.AddMinutes(1), SessionEndReason.SignedOutEverywhere, T.AddMinutes(-1));
        var signOutAfterNewSignIn = signOut with { KeepSessionStartedAt = T.AddSeconds(30) };

        Assert.Null(SessionCutoff.Merge(kick, signOut).KeepSessionStartedAt);
        Assert.Equal(T.AddSeconds(30), SessionCutoff.Merge(kick, signOutAfterNewSignIn).KeepSessionStartedAt);
    }

    [Fact]
    public void MergeScript_ReadsAndWritesTheSameTextFormatAsTheServers()
    {
        // The script parses "ticks|Reason[|keepTicks]" and compares ticks as text: every value the servers write must have
        // no sign, no leading zeros and only letters in the reason.
        foreach (var (known, incoming) in Cases.Select(c => ((SessionCutoff)c[0], (SessionCutoff)c[1])))
        {
            foreach (var value in new[] { RedisActiveUserSessionTracker.FormatValue(known), RedisActiveUserSessionTracker.FormatValue(incoming) })
            {
                Assert.Matches(@"^(0|[1-9][0-9]*)\|[A-Za-z]+(\|(0|[1-9][0-9]*))?$", value);
                Assert.Equal(value, RedisActiveUserSessionTracker.FormatValue(RedisActiveUserSessionTracker.ParseValue(value)!));
            }
        }
    }

    private static readonly Lazy<IConnectionMultiplexer> Redis = new(() => RedisScaleOut.CreateConnection(RedisFactAttribute.Connection!).Value);

    private static RedisKey NewHash() => $"madarik:tests:cutoffs:{Guid.NewGuid():N}";

    [RedisFact]
    public void MergeScript_GivesTheSameResultAsTheServerMerge_ForEveryCase()
    {
        var db = Redis.Value.GetDatabase();
        var hash = NewHash();
        try
        {
            foreach (var (known, incoming) in Cases.Select(c => ((SessionCutoff)c[0], (SessionCutoff)c[1])))
            {
                db.HashSet(hash, "user", RedisActiveUserSessionTracker.FormatValue(known));

                var merged = RedisActiveUserSessionTracker.MergeIntoHash(db, hash, "user", incoming);

                var expected = SessionCutoff.Merge(known, incoming);
                Assert.Equal(expected, merged);
                Assert.Equal(RedisActiveUserSessionTracker.FormatValue(expected), db.HashGet(hash, "user").ToString());
            }

            // Nothing stored, or a value that does not parse: the incoming cutoff is written.
            var first = new SessionCutoff(T, SessionEndReason.Locked);
            Assert.Equal(first, RedisActiveUserSessionTracker.MergeIntoHash(db, hash, "nobody", first));
            db.HashSet(hash, "broken", "not-a-cutoff");
            Assert.Equal(first, RedisActiveUserSessionTracker.MergeIntoHash(db, hash, "broken", first));
        }
        finally
        {
            db.KeyDelete(hash);
        }
    }

    [RedisFact]
    public async Task TwoServersSharingAtOnce_NeverLoseTheLatestCutoff()
    {
        var hash = NewHash();
        var db = Redis.Value.GetDatabase();
        try
        {
            // Many cutoffs of one user from two "servers" in random order; the stored one must be the latest.
            var cutoffs = Enumerable.Range(0, 200)
                .Select(i => new SessionCutoff(T.AddSeconds(i), SessionEndReason.RolesChanged))
                .OrderBy(_ => Random.Shared.Next())
                .ToArray();
            await Task.WhenAll(
                Task.Run(() => { foreach (var c in cutoffs.Where((_, i) => i % 2 == 0)) RedisActiveUserSessionTracker.MergeIntoHash(db, hash, "user", c); }),
                Task.Run(() => { foreach (var c in cutoffs.Where((_, i) => i % 2 == 1)) RedisActiveUserSessionTracker.MergeIntoHash(db, hash, "user", c); }));

            Assert.Equal(T.AddSeconds(199), RedisActiveUserSessionTracker.ParseValue(db.HashGet(hash, "user"))!.CutoffUtc);
        }
        finally
        {
            await db.KeyDeleteAsync(hash);
        }
    }
}
