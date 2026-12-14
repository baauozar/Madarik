using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Application.Common.Security;
using Madarik.Application.Common.Validators;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Madarik.Application.Features.Courses;

/// <summary>The current visitor's relation to a given course (for the details and review page).</summary>
/// <summary>MyRating/MyComment: the current user's review if they wrote one, so it appears in the form and they edit it instead of writing it again.</summary>
public sealed record CourseViewerStateDto(bool IsEnrolled, bool HasReviewed, int? MyRating = null, string? MyComment = null)
{
    /// <summary>The viewer teaches this course (not an admin): no enroll button and no review form.</summary>
    public bool IsOwner { get; init; }

    /// <summary>The viewer's own review, for "Delete my review"; null when they wrote none.</summary>
    public Guid? MyReviewId { get; init; }
}

public sealed record GetCourseViewerStateQuery(Guid CourseId) : IQuery<CourseViewerStateDto>;

public sealed class GetCourseViewerStateQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : IQueryHandler<GetCourseViewerStateQuery, CourseViewerStateDto>
{
    public async ValueTask<CourseViewerStateDto> Handle(GetCourseViewerStateQuery request, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        if (string.IsNullOrEmpty(userId))
            return new CourseViewerStateDto(false, false);

        var enrolled = await dbContext.Enrollments.AsNoTracking()
            .AnyAsync(e => e.CourseId == request.CourseId && e.StudentUserId == userId, ct);
        var mine = await dbContext.CourseReviews.AsNoTracking()
            .Where(r => r.CourseId == request.CourseId && r.ReviewerUserId == userId)
            .Select(r => new { r.Id, r.Rating, r.Comment })
            .FirstOrDefaultAsync(ct);

        return new CourseViewerStateDto(enrolled, mine is not null, mine?.Rating, mine?.Comment)
        {
            IsOwner = await dbContext.IsOwnCourseAsync(currentUser, userId, request.CourseId, ct),
            MyReviewId = mine?.Id
        };
    }
}

/// <summary>
/// Public certificate verification. It always returns the same shape (IsFound=false for a wrong code) so the reply does not reveal which codes exist.
/// </summary>
public sealed record VerifyCertificateQuery(string? Code) : IQuery<CertificateVerificationDto>;

public sealed class VerifyCertificateQueryHandler(IAppDbContext dbContext, IOptions<AppOptions> appOptions)
    : IQueryHandler<VerifyCertificateQuery, CertificateVerificationDto>
{
    public async ValueTask<CertificateVerificationDto> Handle(VerifyCertificateQuery request, CancellationToken ct)
    {
        var normalized = (request.Code ?? string.Empty).Trim().ToUpperInvariant();
        var publicBaseUrl = appOptions.Value.PublicBaseUrl.TrimEnd('/');
        var verifyUrl = $"{publicBaseUrl}/verify/{Uri.EscapeDataString(normalized)}";

        CertificateVerificationDto NotFound(string shownCode) => new(
            IsFound: false,
            VerificationCode: shownCode,
            StudentNameEn: "—",
            StudentNameAr: "—",
            CourseTitleEn: "—",
            CourseTitleAr: "—",
            CompletedAtUtc: DateTime.UnixEpoch,
            VerificationUrl: verifyUrl);

        if (string.IsNullOrWhiteSpace(normalized))
            return NotFound("N/A");

        var enrollment = await dbContext.Enrollments
            .AsNoTracking()
            .Where(e => e.CertificateVerificationCode == normalized && e.IsCompleted && e.Course != null)
            .Select(e => new
            {
                e.CertificateVerificationCode,
                e.StudentDisplayNameEn,
                e.StudentDisplayNameAr,
                e.Course!.TitleEn,
                e.Course!.TitleAr,
                e.CompletedAtUtc,
                e.EnrolledAtUtc,
                e.StudentUserId
            })
            .FirstOrDefaultAsync(ct);

        if (enrollment is null)
            return NotFound(normalized);

        return new CertificateVerificationDto(
            IsFound: true,
            VerificationCode: enrollment.CertificateVerificationCode ?? normalized,
            StudentNameEn: enrollment.StudentDisplayNameEn,
            StudentNameAr: enrollment.StudentDisplayNameAr,
            CourseTitleEn: enrollment.TitleEn,
            CourseTitleAr: enrollment.TitleAr,
            CompletedAtUtc: enrollment.CompletedAtUtc ?? enrollment.EnrolledAtUtc,
            VerificationUrl: $"{publicBaseUrl}/verify/{enrollment.CertificateVerificationCode}",
            OwnerUserId: enrollment.StudentUserId);
    }
}

public sealed class VerifyCertificateQueryValidator : AbstractValidator<VerifyCertificateQuery>
{ public VerifyCertificateQueryValidator() => RuleFor(x => x.Code!).MaximumLength(64); }

public sealed class GetCourseViewerStateQueryValidator : AbstractValidator<GetCourseViewerStateQuery>
{ public GetCourseViewerStateQueryValidator() => RuleFor(x => x.CourseId).Id(); }
