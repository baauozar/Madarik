namespace Madarik.Domain.Common;

/// <summary>
/// A row that is really deleted, not soft-deleted: a private list entry (a saved course, the weekly goal, an inbox notice)
/// holds nothing worth keeping, and a soft-deleted copy would only block saving the same course again and keep data the
/// user removed. AuditAndOutboxInterceptor leaves Remove() on these as a real DELETE.
/// </summary>
public interface IHardDeletable;
