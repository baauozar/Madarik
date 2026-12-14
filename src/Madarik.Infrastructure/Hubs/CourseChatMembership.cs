using System.Collections.Concurrent;
using Madarik.Application.Common.Interfaces;
using Microsoft.AspNetCore.SignalR;
using StackExchange.Redis;

namespace Madarik.Infrastructure.Hubs;

/// <summary>
/// Which connection is in which course lounge, so a refund or removal can pull a user's open connections out of the group.
/// In memory for one server; <see cref="RedisCourseChatConnections"/> when several servers share a Redis backplane.
/// </summary>
public interface ICourseChatConnections
{
    Task AddAsync(string connectionId, Guid courseId, string userId);

    Task RemoveAsync(string connectionId, Guid courseId, string userId);

    Task RemoveConnectionAsync(string connectionId);

    Task<string[]> ConnectionsOfAsync(string userId, Guid courseId);

    /// <summary>Every (connection, course) the user joined in any lounge, to remove them from all of them on a lock.</summary>
    Task<IReadOnlyList<(string ConnectionId, Guid CourseId)>> MembershipsOfAsync(string userId);
}

public static class CourseChatGroups
{
    public static string GroupName(Guid courseId) => $"course_{courseId:N}";
}

public sealed class InMemoryCourseChatConnections : ICourseChatConnections
{
    private readonly ConcurrentDictionary<(string ConnectionId, Guid CourseId), string> _members = new();

    public Task AddAsync(string connectionId, Guid courseId, string userId)
    {
        _members[(connectionId, courseId)] = userId;
        return Task.CompletedTask;
    }

    public Task RemoveAsync(string connectionId, Guid courseId, string userId)
    {
        _members.TryRemove((connectionId, courseId), out _);
        return Task.CompletedTask;
    }

    public Task RemoveConnectionAsync(string connectionId)
    {
        foreach (var key in _members.Keys.Where(k => k.ConnectionId == connectionId).ToList())
            _members.TryRemove(key, out _);
        return Task.CompletedTask;
    }

    public Task<string[]> ConnectionsOfAsync(string userId, Guid courseId)
        => Task.FromResult(_members
            .Where(m => m.Key.CourseId == courseId && string.Equals(m.Value, userId, StringComparison.Ordinal))
            .Select(m => m.Key.ConnectionId)
            .ToArray());

    public Task<IReadOnlyList<(string ConnectionId, Guid CourseId)>> MembershipsOfAsync(string userId)
        => Task.FromResult<IReadOnlyList<(string ConnectionId, Guid CourseId)>>(_members
            .Where(m => string.Equals(m.Value, userId, StringComparison.Ordinal))
            .Select(m => (m.Key.ConnectionId, m.Key.CourseId))
            .ToList());
}

/// <summary>
/// One set per (user, course) of connection ids, one set per connection of the (course, user) pairs it joined, so a
/// disconnect on any server cleans up, and one set per user of (connection, course) pairs, so a lock reaches every lounge. Keys expire after a day without joins (a server that crashed leaves nothing behind).
/// </summary>
public sealed class RedisCourseChatConnections(IConnectionMultiplexer redis) : ICourseChatConnections
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(1);

    private static RedisKey MemberKey(string userId, Guid courseId) => $"madarik:chat:member:{courseId:N}:{userId}";
    private static RedisKey ConnectionKey(string connectionId) => $"madarik:chat:conn:{connectionId}";
    private static RedisKey UserKey(string userId) => $"madarik:chat:user:{userId}";

    public async Task AddAsync(string connectionId, Guid courseId, string userId)
    {
        var db = redis.GetDatabase();
        var batch = db.CreateBatch();
        var tasks = new Task[]
        {
            batch.SetAddAsync(MemberKey(userId, courseId), connectionId),
            batch.KeyExpireAsync(MemberKey(userId, courseId), Lifetime),
            batch.SetAddAsync(ConnectionKey(connectionId), $"{courseId:N}|{userId}"),
            batch.KeyExpireAsync(ConnectionKey(connectionId), Lifetime),
            batch.SetAddAsync(UserKey(userId), $"{connectionId}|{courseId:N}"),
            batch.KeyExpireAsync(UserKey(userId), Lifetime),
        };
        batch.Execute();
        await Task.WhenAll(tasks);
    }

    public async Task RemoveAsync(string connectionId, Guid courseId, string userId)
    {
        var db = redis.GetDatabase();
        await db.SetRemoveAsync(MemberKey(userId, courseId), connectionId);
        await db.SetRemoveAsync(ConnectionKey(connectionId), $"{courseId:N}|{userId}");
        await db.SetRemoveAsync(UserKey(userId), $"{connectionId}|{courseId:N}");
    }

    public async Task RemoveConnectionAsync(string connectionId)
    {
        var db = redis.GetDatabase();
        foreach (var entry in await db.SetMembersAsync(ConnectionKey(connectionId)))
        {
            var parts = entry.ToString().Split('|', 2);
            if (parts.Length == 2 && Guid.TryParseExact(parts[0], "N", out var courseId))
            {
                await db.SetRemoveAsync(MemberKey(parts[1], courseId), connectionId);
                await db.SetRemoveAsync(UserKey(parts[1]), $"{connectionId}|{courseId:N}");
            }
        }
        await db.KeyDeleteAsync(ConnectionKey(connectionId));
    }

    public async Task<string[]> ConnectionsOfAsync(string userId, Guid courseId)
        => [.. (await redis.GetDatabase().SetMembersAsync(MemberKey(userId, courseId))).Select(v => v.ToString())];

    public async Task<IReadOnlyList<(string ConnectionId, Guid CourseId)>> MembershipsOfAsync(string userId)
    {
        var result = new List<(string ConnectionId, Guid CourseId)>();
        foreach (var entry in await redis.GetDatabase().SetMembersAsync(UserKey(userId)))
        {
            var parts = entry.ToString().Split('|', 2);
            if (parts.Length == 2 && Guid.TryParseExact(parts[1], "N", out var courseId))
                result.Add((parts[0], courseId));
        }
        return result;
    }
}

public sealed class CourseChatMembership(IHubContext<CourseChatHub> hub, ICourseChatConnections connections)
    : ICourseChatMembership, ICourseLoungeModeration
{
    // Through the hub context, so with the Redis backplane every server's members hear it.
    public Task MessageHiddenAsync(Guid courseId, Guid messageId, CancellationToken ct = default)
        => hub.Clients.Group(CourseChatGroups.GroupName(courseId))
            .SendAsync(ICourseLoungeModeration.MessageHiddenMethod, messageId.ToString("D"), ct);

    public async Task RemoveUserFromCourseAsync(string userId, Guid courseId, CancellationToken ct = default)
    {
        // With the Redis backplane, RemoveFromGroupAsync reaches a connection held by another server.
        foreach (var connectionId in await connections.ConnectionsOfAsync(userId, courseId))
        {
            await hub.Groups.RemoveFromGroupAsync(connectionId, CourseChatGroups.GroupName(courseId), ct);
            await connections.RemoveAsync(connectionId, courseId, userId);
        }
    }
}
