// The admin's side of the instructor profile review: the queue, the side-by-side review page and the pending count.
// Admin only: anyone else gets "not found" (the count answers 0). Not cached: a decision must show at once.
using FluentValidation;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Paging;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Common;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Instructors.ProfileChanges;

/// <param name="CurrentNameEn">The live (approved) name.</param>
/// <param name="ProposedNameEn">The name in the proposal.</param>
/// <param name="ChangedFieldsCount">How many of the eight text fields differ from the live profile (the queue shows it
/// when the name in the reader's language did not change).</param>
public sealed record PendingProfileChangeItemDto(
    Guid RequestId,
    Guid InstructorProfileId,
    string CurrentNameEn,
    string CurrentNameAr,
    string ProposedNameEn,
    string ProposedNameAr,
    string? PhotoUrl,
    DateTime SubmittedAtUtc,
    int ChangedFieldsCount);

public sealed record GetPendingProfileChangesQuery(int Page = 1, int PageSize = 20) : IQuery<PagedResultDto<PendingProfileChangeItemDto>>;

public sealed class GetPendingProfileChangesQueryValidator : AbstractValidator<GetPendingProfileChangesQuery>
{
    public GetPendingProfileChangesQueryValidator() => RuleFor(x => x.Page).InclusiveBetween(1, Guards.MaxPage);
}

public sealed class GetPendingProfileChangesQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : IQueryHandler<GetPendingProfileChangesQuery, PagedResultDto<PendingProfileChangeItemDto>>
{
    public async ValueTask<PagedResultDto<PendingProfileChangeItemDto>> Handle(GetPendingProfileChangesQuery request, CancellationToken ct)
    {
        if (!currentUser.IsAdmin)
            throw new NotFoundException(nameof(InstructorProfileChangeRequest), "queue");

        var query = PendingProfileChanges.Of(dbContext);
        var (requested, size) = Paging.Normalize(request.Page, request.PageSize);
        var window = await query.CountPageAsync(requested, size, ct);

        var items = await query
            .OrderBy(r => r.SubmittedAtUtc).ThenBy(r => r.Id)   // oldest first
            .Page(window)
            .Select(r => new PendingProfileChangeItemDto(
                r.Id, r.InstructorProfileId,
                r.InstructorProfile!.FullNameEn, r.InstructorProfile.FullNameAr,
                r.FullNameEn, r.FullNameAr,
                r.InstructorProfile.PhotoUrl,
                r.SubmittedAtUtc,
                (r.FullNameEn != r.InstructorProfile.FullNameEn ? 1 : 0) + (r.FullNameAr != r.InstructorProfile.FullNameAr ? 1 : 0)
                + (r.TitleEn != r.InstructorProfile.TitleEn ? 1 : 0) + (r.TitleAr != r.InstructorProfile.TitleAr ? 1 : 0)
                + (r.BioSummaryEn != r.InstructorProfile.BioSummaryEn ? 1 : 0) + (r.BioSummaryAr != r.InstructorProfile.BioSummaryAr ? 1 : 0)
                + (r.BioFullEn != r.InstructorProfile.BioFullEn ? 1 : 0) + (r.BioFullAr != r.InstructorProfile.BioFullAr ? 1 : 0)))
            .ToListAsync(ct);

        return new PagedResultDto<PendingProfileChangeItemDto>(items, window.Page, window.Size, window.Total, window.TotalPages);
    }
}

/// <summary>The number on the admin dashboard and the sidebar badge (0 for anyone who is not an admin).</summary>
public sealed record GetPendingProfileChangeCountQuery : IQuery<int>;

public sealed class GetPendingProfileChangeCountQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : IQueryHandler<GetPendingProfileChangeCountQuery, int>
{
    public async ValueTask<int> Handle(GetPendingProfileChangeCountQuery request, CancellationToken ct)
        => currentUser.IsAdmin ? await PendingProfileChanges.Of(dbContext).CountAsync(ct) : 0;
}

/// <param name="Live">The approved text public pages show now.</param>
/// <param name="Proposed">The instructor's proposal.</param>
/// <param name="RequestRowVersion">Approve and Reject post it back (a resubmit or another admin's decision since refuses them).</param>
/// <param name="ProfileRowVersion">The profile's EditVersion; Approve posts it back (an admin's direct edit since refuses it).</param>
/// <param name="PhotoUrl">The live photo: outside the review, approval leaves it as it is.</param>
public sealed record ProfileChangeForReviewDto(
    Guid RequestId,
    Guid InstructorProfileId,
    ProfileChangeStatus Status,
    DateTime SubmittedAtUtc,
    InstructorProfileText Live,
    InstructorProfileText Proposed,
    string? PhotoUrl,
    byte[] RequestRowVersion,
    byte[] ProfileRowVersion,
    string? RejectionReason,
    DateTime? ReviewedAtUtc)
{
    public bool IsPending => Status == ProfileChangeStatus.Pending;
}

public sealed record GetProfileChangeForReviewQuery(Guid RequestId) : IQuery<ProfileChangeForReviewDto>;

public sealed class GetProfileChangeForReviewQueryValidator : AbstractValidator<GetProfileChangeForReviewQuery>
{
    public GetProfileChangeForReviewQueryValidator() => RuleFor(x => x.RequestId).Id();
}

public sealed class GetProfileChangeForReviewQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : IQueryHandler<GetProfileChangeForReviewQuery, ProfileChangeForReviewDto>
{
    public async ValueTask<ProfileChangeForReviewDto> Handle(GetProfileChangeForReviewQuery request, CancellationToken ct)
    {
        if (!currentUser.IsAdmin)
            throw new NotFoundException(nameof(InstructorProfileChangeRequest), request.RequestId);

        return await dbContext.InstructorProfileChangeRequests
            .AsNoTracking()
            .Where(r => r.Id == request.RequestId && r.InstructorProfile != null)
            .Select(r => new ProfileChangeForReviewDto(
                r.Id,
                r.InstructorProfileId,
                r.Status,
                r.SubmittedAtUtc,
                new InstructorProfileText(
                    r.InstructorProfile!.FullNameEn, r.InstructorProfile.FullNameAr,
                    r.InstructorProfile.TitleEn, r.InstructorProfile.TitleAr,
                    r.InstructorProfile.BioSummaryEn, r.InstructorProfile.BioSummaryAr,
                    r.InstructorProfile.BioFullEn, r.InstructorProfile.BioFullAr),
                new InstructorProfileText(r.FullNameEn, r.FullNameAr, r.TitleEn, r.TitleAr,
                    r.BioSummaryEn, r.BioSummaryAr, r.BioFullEn, r.BioFullAr),
                r.InstructorProfile.PhotoUrl,
                r.RowVersion,
                r.InstructorProfile.EditVersion.ToByteArray(),
                r.RejectionReason,
                r.ReviewedAtUtc))
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException(nameof(InstructorProfileChangeRequest), request.RequestId);
    }
}

internal static class PendingProfileChanges
{
    /// <summary>Pending requests of profiles that still exist (a deleted profile's request leaves the queue).</summary>
    public static IQueryable<InstructorProfileChangeRequest> Of(IAppDbContext dbContext)
        => dbContext.InstructorProfileChangeRequests
            .AsNoTracking()
            .Where(r => r.Status == ProfileChangeStatus.Pending && r.InstructorProfile != null);
}
