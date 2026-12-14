using Madarik.Application.Common.Interfaces;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Admin;

/// <summary>The contents of the JSON backup (categories, courses with their curriculum, coupons). The items are read-only projections.</summary>
public sealed record SystemSnapshotData(
    IReadOnlyList<object> Categories,
    IReadOnlyList<object> Courses,
    IReadOnlyList<object> Coupons);

public sealed record GetSystemSnapshotDataQuery : IQuery<SystemSnapshotData>;

public sealed class GetSystemSnapshotDataQueryHandler(IAppDbContext dbContext)
    : IQueryHandler<GetSystemSnapshotDataQuery, SystemSnapshotData>
{
    public async ValueTask<SystemSnapshotData> Handle(GetSystemSnapshotDataQuery request, CancellationToken ct)
    {
        var categories = await dbContext.Categories
            .AsNoTracking()
            .Select(c => new
            {
                c.Id,
                c.NameEn,
                c.NameAr,
                c.Slug,
                c.ParentCategoryId
            })
            .ToListAsync(ct);

        var courses = await dbContext.Courses
            .AsNoTracking()
            .Select(c => new
            {
                c.Id,
                c.TitleEn,
                c.TitleAr,
                c.Slug,
                c.Price,
                Status = c.Status.ToString(),
                c.TotalDurationMinutes,
                c.EnrolledStudentsCount,
                Sections = c.Sections
                    .OrderBy(s => s.DisplayOrder)
                    .Select(s => new
                    {
                        s.Id,
                        s.TitleEn,
                        s.TitleAr,
                        s.DisplayOrder,
                        Lectures = s.Lectures
                            .OrderBy(l => l.DisplayOrder)
                            .Select(l => new
                            {
                                l.Id,
                                l.TitleEn,
                                l.TitleAr,
                                l.DurationFormatted,
                                l.IsFreePreview,
                                l.DisplayOrder
                            })
                            .ToList()
                    })
                    .ToList()
            })
            .ToListAsync(ct);

        var coupons = await dbContext.Coupons
            .AsNoTracking()
            .Select(cp => new
            {
                cp.Code,
                cp.DiscountPercentage,
                cp.MaxUses,
                cp.UsedCount,
                cp.ExpiresAtUtc,
                cp.IsActive
            })
            .ToListAsync(ct);

        return new SystemSnapshotData(
            categories.Cast<object>().ToList(),
            courses.Cast<object>().ToList(),
            coupons.Cast<object>().ToList());
    }
}
