namespace Madarik.Application.Common.Interfaces;

/// <summary>
/// One place to record security and admin events in the activity log (AdminAuditLogs).
/// Replaces the repeated <c>new AdminAuditLog(...)</c> in controllers, and picks up the user and IP automatically.
/// </summary>
public interface IActivityLogger
{
    /// <summary>Adds the log entry and saves it immediately.</summary>
    Task LogAsync(
        string action,
        string targetEntity,
        string targetId,
        string details,
        CancellationToken ct = default,
        string? actorUserId = null,
        string? actorEmail = null);

    /// <summary>Adds the log entry without saving; it is saved with the next SaveChanges in the same operation.</summary>
    Task StageAsync(
        string action,
        string targetEntity,
        string targetId,
        string details,
        CancellationToken ct = default,
        string? actorUserId = null,
        string? actorEmail = null);
}
