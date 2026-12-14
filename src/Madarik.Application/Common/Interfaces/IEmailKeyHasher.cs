namespace Madarik.Application.Common.Interfaces;

/// <summary>
/// Turns an email address into a store key with a keyed hash (HMAC-SHA256 under a server secret), for the sign-in
/// counters and the mail throttles. A plain hash of an email can be checked against any guessed address, so anyone who
/// could read the shared store (Redis) or a log line would learn which addresses are registered; the keyed hash says
/// nothing without the secret.
/// </summary>
public interface IEmailKeyHasher
{
    /// <summary>
    /// The address as the database matches it (<see cref="Madarik.Domain.Common.EmailSpelling.Canonical"/>, upper case):
    /// every spelling that reaches one account is one key. Upper-case hex, 64 characters.
    /// </summary>
    string Hash(string email);

    /// <summary>
    /// The inbox the address delivers to (<see cref="Madarik.Domain.Common.EmailSpelling.Mailbox"/>): "+tag" variants (at the
    /// providers that treat "+" as a sub-address) and Gmail dot variants are one key. Only for limiting mail to one inbox; never for a sign-in counter, since two accounts can
    /// share an inbox. Upper-case hex, 64 characters, never equal to <see cref="Hash"/> of any address.
    /// </summary>
    string HashMailbox(string email);
}
