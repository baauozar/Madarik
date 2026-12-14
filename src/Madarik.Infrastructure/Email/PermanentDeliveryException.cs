namespace Madarik.Infrastructure.Email;

/// <summary>
/// A mail that can never be delivered (malformed address, or the server refused the recipient). The outbox dead-letters
/// it at once instead of retrying five times, and it does not count against the SMTP circuit breaker: the server is fine.
/// </summary>
public sealed class PermanentDeliveryException(string message, Exception? inner = null) : Exception(message, inner);
