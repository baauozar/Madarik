namespace Madarik.Domain.Enums;

/// <summary>
/// The sent record's own state. The outbox row is purged after 30 days while the record lives 365, so
/// housekeeping copies the final state (Sent or Failed) onto the record before the outbox row goes.
/// </summary>
public enum OfficialEmailStatus
{
    Queued = 0,
    Sent = 1,
    Failed = 2
}

/// <summary>The language of a composed email: its fixed signature and the &lt;html lang&gt; follow it.</summary>
public enum MailLanguage
{
    Arabic = 0,
    English = 1
}

/// <summary>The text direction of a composed email; it follows the language by default and the admin may override it.</summary>
public enum MailDirection
{
    RightToLeft = 0,
    LeftToRight = 1
}
