using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Madarik.Domain.Common;

public interface IDomainEvent
{
    /// <summary>Whoever raises the event passes in the time from the injected TimeProvider (the Domain does not read the clock itself).</summary>
    DateTime OccurredOnUtc { get; }
}

public abstract class BaseEntity
{
    [Key]
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public bool IsDeleted { get; set; }
    public DateTime? DeletedAtUtc { get; set; }
    public string? DeletedBy { get; set; }

    /// <summary>Soft delete. The deletion time and the user who deleted are filled by AuditAndOutboxInterceptor on save.</summary>
    public void MarkDeleted() => IsDeleted = true;

    [Timestamp]
    public byte[] RowVersion { get; set; } = [];

    private readonly List<IDomainEvent> _domainEvents = [];

    [NotMapped]
    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents.AsReadOnly();

    public void AddDomainEvent(IDomainEvent domainEvent)
    {
        if (domainEvent is not null)
        {
            _domainEvents.Add(domainEvent);
        }
    }

    public void RemoveDomainEvent(IDomainEvent domainEvent) => _domainEvents.Remove(domainEvent);

    public void ClearDomainEvents() => _domainEvents.Clear();
}
