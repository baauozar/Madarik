using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Paging;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Admin;

/// <summary>
/// The admin's enrollments page: search, filtering and paging inside the database
/// (the page used to load 1000 enrollments into memory and then filter, so results after the first thousand disappeared).
/// Status: all | inprogress | completed.
/// </summary>
public sealed record GetAdminEnrollmentsPageQuery(string? Search, string? Status, int Page = 1, int PageSize = 50)
    : IQuery<AdminEnrollmentsPageDto>;

public sealed record AdminEnrollmentsPageDto(
    IReadOnlyList<AdminEnrollmentItemDto> Items,
    int TotalCount,
    int CompletedCount,
    int FilteredCount,
    int Page,
    int TotalPages);

public sealed class GetAdminEnrollmentsPageQueryValidator : AbstractValidator<GetAdminEnrollmentsPageQuery>
{
    public GetAdminEnrollmentsPageQueryValidator()
    {
        RuleFor(x => x.Search!).MaximumLength(100);
        RuleFor(x => x.Status).Must(s => s is null or "" or "all" or "inprogress" or "completed");
        RuleFor(x => x.Page).InclusiveBetween(1, 100_000);
        RuleFor(x => x.PageSize).InclusiveBetween(1, 200);
    }
}

public sealed class GetAdminEnrollmentsPageQueryHandler(IAppDbContext dbContext)
    : IQueryHandler<GetAdminEnrollmentsPageQuery, AdminEnrollmentsPageDto>
{
    public async ValueTask<AdminEnrollmentsPageDto> Handle(GetAdminEnrollmentsPageQuery request, CancellationToken ct)
    {
        var all = dbContext.Enrollments.AsNoTracking();
        var total = await all.CountAsync(ct);
        var completed = await all.CountAsync(e => e.IsCompleted, ct);

        var query = all;
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var term = request.Search.Trim();
            query = query.Where(e =>
                e.StudentDisplayNameEn.Contains(term) ||
                e.StudentDisplayNameAr.Contains(term) ||
                (e.CertificateVerificationCode != null && e.CertificateVerificationCode.Contains(term)) ||
                (e.Course != null && (e.Course.TitleEn.Contains(term) || e.Course.TitleAr.Contains(term))));
        }

        query = (request.Status ?? "all") switch
        {
            "completed" => query.Where(e => e.IsCompleted),
            "inprogress" => query.Where(e => !e.IsCompleted),
            _ => query
        };

        var window = await query.CountPageAsync(request.Page, request.PageSize, ct);

        var items = await query
            .OrderByDescending(e => e.EnrolledAtUtc).ThenBy(e => e.Id)
            .Page(window)
            .Select(e => new AdminEnrollmentItemDto(
                e.Id,
                e.StudentDisplayNameEn,
                e.StudentDisplayNameAr,
                e.Course != null ? e.Course.TitleEn : "—",
                e.Course != null ? e.Course.TitleAr : "—",
                e.ProgressPercentage,
                e.IsCompleted,
                e.CertificateVerificationCode,
                e.EnrolledAtUtc))
            .ToListAsync(ct);

        return new AdminEnrollmentsPageDto(items, total, completed, window.Total, window.Page, window.TotalPages);
    }
}
