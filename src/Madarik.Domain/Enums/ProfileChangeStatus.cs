namespace Madarik.Domain.Enums;

/// <summary>The state of an instructor's proposed profile text. A withdrawn request is removed (soft delete), not a status.</summary>
public enum ProfileChangeStatus
{
    Pending = 0,
    Approved = 1,
    Rejected = 2
}
