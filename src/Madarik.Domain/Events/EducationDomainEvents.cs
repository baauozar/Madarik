using Madarik.Domain.Common;

namespace Madarik.Domain.Events
{
    public sealed record CourseCreatedDomainEvent(
        Guid CourseId,
        string TitleEn,
        string TitleAr,
        string SlugEn,
        string SlugAr,
        decimal Price,
        DateTime OccurredOnUtc) : IDomainEvent;
}
