using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Admin;

public sealed record AdminEnrollmentItemDto(
    Guid Id,
    string StudentName,       // English (the CSV export and search keep one column)
    string StudentNameAr,
    string CourseTitleEn,
    string CourseTitleAr,
    int ProgressPercentage,
    bool IsCompleted,
    string? CertificateVerificationCode,
    DateTime EnrolledAtUtc);

public sealed record GetAdminEnrollmentsQuery(int Take = 500) : IQuery<IReadOnlyList<AdminEnrollmentItemDto>>;

public sealed class GetAdminEnrollmentsQueryHandler(IAppDbContext dbContext)
    : IQueryHandler<GetAdminEnrollmentsQuery, IReadOnlyList<AdminEnrollmentItemDto>>
{
    public async ValueTask<IReadOnlyList<AdminEnrollmentItemDto>> Handle(GetAdminEnrollmentsQuery request, CancellationToken ct)
    {
        return await dbContext.Enrollments
            .AsNoTracking()
            .OrderByDescending(e => e.EnrolledAtUtc)
            .Take(Math.Clamp(request.Take, 1, 5000))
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
    }
}

public sealed class GetAdminEnrollmentsQueryValidator : AbstractValidator<GetAdminEnrollmentsQuery>
{ public GetAdminEnrollmentsQueryValidator() => RuleFor(x => x.Take).InclusiveBetween(1, 5000); }
