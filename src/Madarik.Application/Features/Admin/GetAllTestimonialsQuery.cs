// Simple reads for admin pages.
// They return DTOs with only the fields the page shows, not Domain entities.
using Madarik.Application.Common.Interfaces;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Admin;

public sealed record AdminTestimonialDto(
    Guid Id, string StudentNameEn, string StudentNameAr, string QuoteEn, string QuoteAr, string? AvatarUrl, int DisplayOrder)
{
    /// <summary>The row's version when read: the edit form sends it back, so saving an old version is rejected instead of overwriting a newer edit.</summary>
    public byte[]? RowVersion { get; init; }
}

public sealed record GetAllTestimonialsQuery : IQuery<IReadOnlyList<AdminTestimonialDto>>;

public sealed class GetAllTestimonialsQueryHandler(IAppDbContext dbContext)
    : IQueryHandler<GetAllTestimonialsQuery, IReadOnlyList<AdminTestimonialDto>>
{
    public async ValueTask<IReadOnlyList<AdminTestimonialDto>> Handle(GetAllTestimonialsQuery request, CancellationToken ct)
        => await dbContext.Testimonials
            .AsNoTracking()
            .OrderBy(t => t.DisplayOrder)
            .ThenByDescending(t => t.CreatedAtUtc)
            .Select(t => new AdminTestimonialDto(t.Id, t.StudentNameEn, t.StudentNameAr, t.QuoteEn, t.QuoteAr, t.AvatarUrl, t.DisplayOrder) { RowVersion = t.RowVersion })
            .ToListAsync(ct);
}

// ─── Instructors and join applications ───
