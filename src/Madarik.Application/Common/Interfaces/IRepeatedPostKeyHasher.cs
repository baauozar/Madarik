namespace Madarik.Application.Common.Interfaces;

/// <summary>
/// Turns a sender and the text of a post into a throttle key with a keyed hash (HMAC-SHA256 under a server secret), so
/// the shared store (Redis) holds nothing that a guess of a short note or a known email could be checked against.
/// The same on every server that shares the secret (see <see cref="INetworkKeyHasher"/>, the same approach).
/// </summary>
public interface IRepeatedPostKeyHasher
{
    /// <returns>Upper-case hex, 64 characters.</returns>
    string Hash(string text);
}
