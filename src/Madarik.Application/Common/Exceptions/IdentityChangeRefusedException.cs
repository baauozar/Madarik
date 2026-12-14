namespace Madarik.Application.Common.Exceptions;

/// <summary>
/// Identity refused to save an account change (a concurrency failure, a validator): the change must never be reported or
/// audited as done, and nothing that follows it (a session cutoff) may run. Derives from InvalidOperationException, which
/// callers that only need "it failed" already catch.
/// </summary>
public sealed class IdentityChangeRefusedException(string message) : InvalidOperationException(message);
