using System.Collections.Concurrent;

namespace Madarik.Infrastructure.Identity;

/// <summary>
/// "This account has two-factor on", remembered per user for <see cref="Lifetime"/>. Staff signed in through a
/// remembered device have no amr=mfa claim, and the hub checks never trust that claim, so without it every staff page and
/// hub call read the account. Only the positive answer is kept, so turning 2FA on takes effect at once. Turning it off or
/// an admin reset forgets the entry on this server; another server keeps it for at most <see cref="Lifetime"/>.
/// A reader takes <see cref="Generation"/> before reading the account and passes it to <see cref="RememberEnabled"/>:
/// a "2FA on" read before a turn-off was saved, and remembered after its <see cref="Forget"/>, is not kept. Singleton.
/// </summary>
public sealed class TwoFactorStatusCache(TimeProvider clock)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<string, DateTimeOffset> _enabledUntil = new(StringComparer.Ordinal);

    // One counter for every user: Forget is rare (2FA changes), and a needless miss only costs one account read.
    private long _generation;

    /// <summary>Changes on every <see cref="Forget"/>; read it before reading the account.</summary>
    public long Generation => Interlocked.Read(ref _generation);

    public bool IsKnownEnabled(string userId)
    {
        if (!_enabledUntil.TryGetValue(userId, out var until))
            return false;
        if (clock.GetUtcNow() < until)
            return true;

        _enabledUntil.TryRemove(new KeyValuePair<string, DateTimeOffset>(userId, until));
        return false;
    }

    /// <param name="readGeneration">The <see cref="Generation"/> taken before the account was read.</param>
    public void RememberEnabled(string userId, long readGeneration)
    {
        if (Generation != readGeneration)
            return;

        _enabledUntil[userId] = clock.GetUtcNow() + Lifetime;

        // A Forget that ran between the check and the write: drop what was just written.
        if (Generation != readGeneration)
            _enabledUntil.TryRemove(userId, out _);
    }

    public void Forget(string userId)
    {
        Interlocked.Increment(ref _generation);
        _enabledUntil.TryRemove(userId, out _);
    }
}
