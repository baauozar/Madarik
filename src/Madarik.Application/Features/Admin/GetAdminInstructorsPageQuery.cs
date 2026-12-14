using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Paging;
using Madarik.Application.Features.Instructors.DTOs;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Admin;

public sealed record GetAdminInstructorsPageQuery(int Page = 1, int PageSize = 20) : IQuery<PagedResultDto<InstructorCardDto>>;

public sealed class GetAdminInstructorsPageQueryHandler(IAppDbContext dbContext)
    : IQueryHandler<GetAdminInstructorsPageQuery, PagedResultDto<InstructorCardDto>>
{
    public async ValueTask<PagedResultDto<InstructorCardDto>> Handle(GetAdminInstructorsPageQuery request, CancellationToken ct)
    {
        var query = dbContext.InstructorProfiles.AsNoTracking();
        var (requested, size) = Paging.Normalize(request.Page, request.PageSize);
        var window = await query.CountPageAsync(requested, size, ct);

        var items = await query
            .OrderByDescending(i => i.CreatedAtUtc).ThenBy(i => i.Id)
            .Page(window)
            .Select(i => new InstructorCardDto(
                i.Id, i.FullNameEn, i.FullNameAr, i.TitleEn, i.TitleAr,
                i.BioSummaryEn, i.BioSummaryAr, i.BioFullEn, i.BioFullAr, i.PhotoUrl,
                System.Math.Round(i.Courses.SelectMany(c => c.Reviews).Select(r => (decimal?)r.Rating).Average() ?? 0m, 2),
                i.Courses.Count)
            { RowVersion = i.EditVersion.ToByteArray() })
            .ToListAsync(ct);

        return new PagedResultDto<InstructorCardDto>(items, window.Page, window.Size, window.Total, window.TotalPages);
    }
}
