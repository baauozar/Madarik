using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Enums;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Classroom.Queries;

/// <summary>Final projects submitted to this instructor's courses only (the admin sees all).</summary>
public sealed record GetInstructorSubmissionsQuery(
    string InstructorUserId,
    bool IncludeAllCourses = false,
    int Take = 100) : IQuery<IReadOnlyList<ProjectSubmissionDto>>;

public sealed class GetInstructorSubmissionsQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : IQueryHandler<GetInstructorSubmissionsQuery, IReadOnlyList<ProjectSubmissionDto>>
{
    public async ValueTask<IReadOnlyList<ProjectSubmissionDto>> Handle(GetInstructorSubmissionsQuery request, CancellationToken ct)
    {
        var seeAll = request.IncludeAllCourses || currentUser.IsAdmin;

        var query = dbContext.ProjectSubmissions
            .AsNoTracking()
            .Where(p => p.Enrollment != null && p.Enrollment.Course != null);

        if (!seeAll)
        {
            query = query.Where(p =>
                p.Enrollment!.Course!.InstructorProfile != null &&
                p.Enrollment.Course.InstructorProfile.ApplicationUserId == request.InstructorUserId);
        }

        return await query
            .OrderBy(p => p.Status == SubmissionStatus.PendingReview ? 0 : 1)
            .ThenByDescending(p => p.SubmittedAtUtc)
            .Take(Math.Clamp(request.Take, 1, 500))
            .Select(p => new ProjectSubmissionDto(
                p.Id,
                p.EnrollmentId,
                p.Enrollment!.Course!.TitleEn,
                p.Enrollment.Course.TitleAr,
                p.StudentName,
                p.GitHubRepositoryUrl,
                p.StudentNotes,
                p.InstructorFeedback,
                p.Status,
                p.SubmittedAtUtc))
            .ToListAsync(ct);
    }
}

public sealed class GetInstructorSubmissionsQueryValidator : AbstractValidator<GetInstructorSubmissionsQuery>
{
    public GetInstructorSubmissionsQueryValidator()
    {
        RuleFor(x => x.InstructorUserId).UserId();
        RuleFor(x => x.Take).InclusiveBetween(1, 500);
    }
}
