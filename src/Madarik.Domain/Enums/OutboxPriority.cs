namespace Madarik.Domain.Enums;

/// <summary>
/// Send order in the outbox: High (account security mail such as confirmation and password links) goes before Normal,
/// so a large announcement batch never delays a sign-up or reset link.
/// </summary>
public enum OutboxPriority
{
    Normal = 0,
    High = 1
}
