using Madarik.Domain.Common;

namespace Madarik.Domain.Entities;

public sealed class AdminAuditLog : BaseEntity, ICreationTimed
{
    public string AdminUserId { get; private set; } = string.Empty;
    public string AdminEmail { get; private set; } = string.Empty;
    public string ActionName { get; private set; } = string.Empty;
    public string TargetEntity { get; private set; } = string.Empty;
    public string TargetId { get; private set; } = string.Empty;
    public string Details { get; private set; } = string.Empty;
    public string IpAddress { get; private set; } = "127.0.0.1";
    public DateTime OccurredAtUtc { get; private set; }

    private AdminAuditLog() { } // EF Core

    public AdminAuditLog(
        string adminUserId,
        string adminEmail,
        string actionName,
        string targetEntity,
        string targetId,
        string details,
        string ipAddress = "127.0.0.1",
        DateTime? occurredAtUtc = null)
    {
        AdminUserId = adminUserId ?? "system";
        AdminEmail = adminEmail ?? "system";   // a background job, not an address
        ActionName = actionName ?? string.Empty;
        TargetEntity = targetEntity ?? string.Empty;
        TargetId = targetId ?? string.Empty;
        Details = details ?? string.Empty;
        IpAddress = string.IsNullOrWhiteSpace(ipAddress) ? "127.0.0.1" : ipAddress;
        OccurredAtUtc = occurredAtUtc ?? default;
    }

    public void StampCreated(DateTime nowUtc)
    {
        if (OccurredAtUtc == default)
            OccurredAtUtc = nowUtc;
    }

    /// <summary>
    /// A log written by the deleted account or that mentions it: what stays is that an action happened and when, without the email, the IP and the details
    /// (the details may carry old values such as an email or the text of a note).
    /// </summary>
    public void ErasePersonalData(string tombstoneUserId, bool writtenByErasedUser, bool aboutErasedUser)
    {
        if (aboutErasedUser)
            TargetId = tombstoneUserId;
        if (writtenByErasedUser)
        {
            AdminUserId = tombstoneUserId;
            AdminEmail = ErasedPerson.Email;
            IpAddress = "0.0.0.0";
        }
        Details = "[erased]";
    }
}
