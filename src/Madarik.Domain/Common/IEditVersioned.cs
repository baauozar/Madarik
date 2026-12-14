namespace Madarik.Domain.Common;

/// <summary>
/// An entity with a shared edit form and counters that other people change (enrolments, reviews). RowVersion changes on every UPDATE,
/// so an instructor's edit would be rejected with "someone else edited it" if a student enrolled during the edit. This version changes only when
/// the content itself changes: AuditAndOutboxInterceptor renews it on every save that touches a property not marked with <see cref="DenormalizedCounterAttribute"/>,
/// and counters updated with ExecuteUpdate never pass through it at all.
/// </summary>
public interface IEditVersioned
{
    Guid EditVersion { get; set; }
}

/// <summary>
/// Not part of the edit form: a value computed from other rows (enrolments, reviews, the average rating) or set from
/// elsewhere (the admin's "featured" toggle on the course list). Changing it does not renew <see cref="IEditVersioned.EditVersion"/>,
/// so it never rejects an open edit form.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class DenormalizedCounterAttribute : Attribute;
