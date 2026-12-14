// Simple reads for admin pages.
// They return DTOs with only the fields the page shows, not Domain entities.
using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Paging;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Enums;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Admin;

public sealed record InstructorApplicationItemDto(
    Guid Id, string FullNameEn, string FullNameAr, string TitleEn, string TitleAr, string BioEn, string BioAr,
    InstructorApplicationStatus Status, string? RejectionReason, DateTime CreatedAtUtc);

/// <param name="TotalCount">Every application with the status asked for, not only the rows of this page.</param>
public sealed record InstructorApplicationsPageDto(IReadOnlyList<InstructorApplicationItemDto> Items, int Page, int TotalPages, int TotalCount);

public sealed record GetInstructorApplicationsPageQuery(InstructorApplicationStatus? Status, int Page, int PageSize)
    : IQuery<InstructorApplicationsPageDto>;

public sealed class GetInstructorApplicationsPageQueryHandler(IAppDbContext dbContext)
    : IQueryHandler<GetInstructorApplicationsPageQuery, InstructorApplicationsPageDto>
{
    public async ValueTask<InstructorApplicationsPageDto> Handle(GetInstructorApplicationsPageQuery request, CancellationToken ct)
    {
        var pageSize = Math.Clamp(request.PageSize, 1, 100);
        var query = dbContext.InstructorApplications.AsNoTracking().AsQueryable();
        if (request.Status.HasValue)
            query = query.Where(a => a.Status == request.Status.Value);

        var window = await query.CountPageAsync(request.Page, pageSize, ct);

        var items = await query
            .OrderBy(a => a.Status)
            .ThenByDescending(a => a.CreatedAtUtc).ThenBy(a => a.Id)
            .Page(window)
            .Select(a => new InstructorApplicationItemDto(a.Id, a.FullNameEn, a.FullNameAr, a.TitleEn, a.TitleAr,
                a.BioEn, a.BioAr, a.Status, a.RejectionReason, a.CreatedAtUtc))
            .ToListAsync(ct);

        return new InstructorApplicationsPageDto(items, window.Page, window.TotalPages, window.Total);
    }
}

public sealed class GetInstructorApplicationsPageQueryValidator : AbstractValidator<GetInstructorApplicationsPageQuery>
{
    public GetInstructorApplicationsPageQueryValidator()
    {
        RuleFor(x => x.Status).IsInEnum().When(x => x.Status.HasValue);
        RuleFor(x => x.Page).InclusiveBetween(1, Guards.MaxPage);
        RuleFor(x => x.PageSize).InclusiveBetween(1, 100);
    }
}
