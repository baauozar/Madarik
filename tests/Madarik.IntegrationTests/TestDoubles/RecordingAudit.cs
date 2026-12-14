using Madarik.Application.Common.Interfaces;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>An audit logger that remembers each row (action and details), logged or staged.</summary>
public sealed class RecordingAudit : IActivityLogger
{
    public List<(string Action, string Details)> Rows { get; } = [];

    public IEnumerable<string> Actions => Rows.Select(r => r.Action);

    public Task LogAsync(string action, string targetEntity, string targetId, string details, CancellationToken ct = default, string? actorUserId = null, string? actorEmail = null)
    {
        Rows.Add((action, details));
        return Task.CompletedTask;
    }

    public Task StageAsync(string action, string targetEntity, string targetId, string details, CancellationToken ct = default, string? actorUserId = null, string? actorEmail = null)
        => LogAsync(action, targetEntity, targetId, details, ct, actorUserId, actorEmail);
}
