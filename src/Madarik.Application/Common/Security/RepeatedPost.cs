using Madarik.Application.Common.Interfaces;

namespace Madarik.Application.Common.Security;

/// <summary>
/// A double click posts a form twice (the page's submit-once guard loads after first paint). For notes, questions,
/// blog comments and contact messages the second identical post from the same sender within <see cref="Window"/> is
/// the first one again: no second row, and the caller shows the same success answer. The key holds a keyed hash
/// (HMAC under a server secret, <see cref="IRepeatedPostKeyHasher"/>) of the sender and content, never the text itself,
/// and without the secret a guessed note or email cannot be checked against it (the throttle store can be Redis).
/// </summary>
public static class RepeatedPost
{
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(10);

    /// <summary>The throttle key for one sender and one content: "repeat:{kind}:{keyed hash of sender and content}".</summary>
    public static string Key(IRepeatedPostKeyHasher hasher, string kind, string sender, params string?[] content)
    {
        var text = string.Join('\u001F', content.Select(c => c?.Trim() ?? string.Empty).Prepend(sender.Trim().ToUpperInvariant()));
        return $"repeat:{kind}:{hasher.Hash(text)[..32]}";
    }

    /// <summary>
    /// Saves unless the same post was saved moments ago. Returns false for a repeat (nothing saved). When the save throws,
    /// the key is released so a real retry is not swallowed.
    /// </summary>
    public static async Task<bool> SaveOnceAsync(IRequestThrottle throttle, string key, Func<Task> save, CancellationToken ct)
    {
        if (!(await throttle.TryAcquireAsync(key, Window, ct)).Acquired)
            return false;
        try
        {
            await save();
            return true;
        }
        catch
        {
            await throttle.ReleaseAsync(key, CancellationToken.None);
            throw;
        }
    }
}
