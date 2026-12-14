namespace Madarik.Application.Common.Interfaces;

/// <summary>
/// Turns a client network (an IPv4 address or IPv6 /64) into a throttle key with a keyed hash (HMAC-SHA256 under a
/// server secret). A plain hash of an IPv4 address can be reversed by trying all 2^32 addresses; without the secret the
/// key in the shared store (Redis) says nothing about who signed up. The same on every server that shares the secret.
/// </summary>
public interface INetworkKeyHasher
{
    /// <returns>Upper-case hex, 64 characters.</returns>
    string Hash(string network);
}
