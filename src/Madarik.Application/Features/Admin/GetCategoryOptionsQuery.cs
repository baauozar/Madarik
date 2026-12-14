// Simple reads for admin pages.
// They return DTOs with only the fields the page shows, not Domain entities.
using Madarik.Application.Common.Interfaces;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Admin;

/// <summary>Options for the category list (Id → "EN / AR") for edit forms.</summary>
public sealed record GetCategoryOptionsQuery : IQuery<IReadOnlyList<KeyValuePair<Guid, string>>>;

public sealed class GetCategoryOptionsQueryHandler(IAppDbContext dbContext)
    : IQueryHandler<GetCategoryOptionsQuery, IReadOnlyList<KeyValuePair<Guid, string>>>
{
    public async ValueTask<IReadOnlyList<KeyValuePair<Guid, string>>> Handle(GetCategoryOptionsQuery request, CancellationToken ct)
        => await dbContext.Categories
            .AsNoTracking()
            .OrderBy(c => c.NameEn)
            .Select(c => new KeyValuePair<Guid, string>(c.Id, c.NameEn + " / " + c.NameAr))
            .ToListAsync(ct);
}

// ─── Student testimonials ───
