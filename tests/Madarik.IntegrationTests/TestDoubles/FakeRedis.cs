using System.Reflection;
using Madarik.Application.Common.Interfaces;
using Madarik.Infrastructure.Caching;
using StackExchange.Redis;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>
/// A Redis connection that can be down and come back, with one hash per key, for the session-cutoff code paths
/// (HashSet, the cutoff merge script, HashGetAll, the compare-and-delete script, Publish, ConnectionRestored). Every other
/// call returns its default value.
/// </summary>
public sealed class FakeRedis
{
    private EventHandler<ConnectionFailedEventArgs>? _restored;

    public FakeRedis(bool connected)
    {
        Connected = connected;
        Connection = Proxy<IConnectionMultiplexer>.Create(OnConnection);
        Database = Proxy<IDatabase>.Create(OnDatabase);
        Subscriber = Proxy<ISubscriber>.Create((method, args) =>
        {
            if (method.Name == nameof(ISubscriber.Publish))
                Published.Add(args![1]!.ToString()!);
            return null;
        });
    }

    public bool Connected { get; set; }

    public IConnectionMultiplexer Connection { get; }

    public Dictionary<string, Dictionary<string, string>> Hashes { get; } = [];

    public List<string> Published { get; } = [];

    /// <summary>The fields named in each compare-and-delete call (deleted or not: their value may have changed).</summary>
    public List<string[]> Deleted { get; } = [];

    private IDatabase Database { get; }

    private ISubscriber Subscriber { get; }

    public Dictionary<string, string> Hash(RedisKey key)
    {
        if (!Hashes.TryGetValue(key.ToString(), out var hash))
            Hashes[key.ToString()] = hash = [];
        return hash;
    }

    /// <summary>The connection comes back: the multiplexer raises ConnectionRestored.</summary>
    public void Restore()
    {
        Connected = true;
        _restored?.Invoke(Connection, null!);
    }

    private object? OnConnection(MethodInfo method, object?[]? args)
    {
        switch (method.Name)
        {
            case "get_IsConnected":
                return Connected;
            case nameof(IConnectionMultiplexer.GetDatabase):
                return Database;
            case nameof(IConnectionMultiplexer.GetSubscriber):
                return Subscriber;
            case "add_ConnectionRestored":
                _restored += (EventHandler<ConnectionFailedEventArgs>)args![0]!;
                return null;
            case "remove_ConnectionRestored":
                _restored -= (EventHandler<ConnectionFailedEventArgs>)args![0]!;
                return null;
            default:
                return null;
        }
    }

    private object? OnDatabase(MethodInfo method, object?[]? args)
    {
        switch (method.Name)
        {
            case nameof(IDatabase.HashSet) when args is { Length: 5 }:
                Hash((RedisKey)args[0]!)[args[1]!.ToString()!] = args[2]!.ToString()!;
                return true;
            case nameof(IDatabase.ScriptEvaluate) when args is [string, RedisKey[] keys, RedisValue[] values, ..]:
                {
                    // Stands in for RedisActiveUserSessionTracker.MergeScript (the real script is checked against Redis in
                    // SessionCutoffMergeTests): merge with the stored value, store and return the result.
                    var hash = Hash(keys[0]);
                    var incoming = RedisActiveUserSessionTracker.ParseValue(values[1].ToString())!;
                    var merged = hash.TryGetValue(values[0].ToString(), out var stored) && RedisActiveUserSessionTracker.ParseValue(stored) is { } known
                        ? SessionCutoff.Merge(known, incoming)
                        : incoming;
                    hash[values[0].ToString()] = RedisActiveUserSessionTracker.FormatValue(merged);
                    return RedisResult.Create((RedisValue)hash[values[0].ToString()]);
                }
            case nameof(IDatabase.HashGetAllAsync):
                return Task.FromResult(Hash((RedisKey)args![0]!)
                    .Select(e => new HashEntry(e.Key, e.Value)).ToArray());
            case nameof(IDatabase.ScriptEvaluateAsync) when args is [RedisSessionCutoffSync.DeleteIfUnchangedScript, RedisKey[] keys, RedisValue[] pairs, ..]:
                {
                    // Stands in for RedisSessionCutoffSync.DeleteIfUnchangedScript (the real script runs in RedisScaleOutTests):
                    // deletes a field only while it still holds the value read.
                    var hash = Hash(keys[0]);
                    Deleted.Add([.. pairs.Where((_, i) => i % 2 == 0).Select(f => f.ToString())]);
                    var removed = 0L;
                    for (var i = 0; i < pairs.Length; i += 2)
                    {
                        if (hash.TryGetValue(pairs[i].ToString(), out var current) && current == pairs[i + 1].ToString())
                            removed += hash.Remove(pairs[i].ToString()) ? 1 : 0;
                    }
                    return Task.FromResult(RedisResult.Create(removed));
                }
            default:
                return null;
        }
    }

    public class Proxy<T> : DispatchProxy where T : class
    {
        private Func<MethodInfo, object?[]?, object?> _handler = (_, _) => null;

        public static T Create(Func<MethodInfo, object?[]?, object?> handler)
        {
            var proxy = Create<T, Proxy<T>>();
            ((Proxy<T>)(object)proxy)._handler = handler;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var result = _handler(targetMethod!, args);
            if (result is not null)
                return result;

            var returnType = targetMethod!.ReturnType;
            if (returnType == typeof(Task))
                return Task.CompletedTask;
            if (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(Task<>))
            {
                var inner = returnType.GetGenericArguments()[0];
                return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(inner)
                    .Invoke(null, [inner.IsValueType ? Activator.CreateInstance(inner) : null]);
            }
            return returnType.IsValueType && returnType != typeof(void) ? Activator.CreateInstance(returnType) : null;
        }
    }
}
