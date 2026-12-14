using Madarik.Application.Common.Interfaces;

namespace Madarik.Application.Common.Exceptions;

/// <summary>
/// An account change of several Identity saves stopped after some of them were saved (a later save was refused). What
/// was saved is in effect, so the caller still audits it and ends the sessions it calls for, then reports a failure; the
/// change is written to be idempotent, so a retry finishes it.
/// </summary>
/// <param name="user">The account that was partly changed.</param>
/// <param name="savedSteps">The steps that were saved, in plain English for the audit row.</param>
/// <param name="message">What Identity said when it refused the next step.</param>
public sealed class IdentityChangePartlySavedException(IdentityUserSummary user, string savedSteps, string message)
    : InvalidOperationException(message)
{
    public IdentityUserSummary User { get; } = user;

    public string SavedSteps { get; } = savedSteps;
}
