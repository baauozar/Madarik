// The instructor's "My profile" page: read the live profile and the pending proposal, and save a proposal.
// Saving never writes the public profile: it upserts the one Pending change request an admin reviews.
using FluentValidation;
using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Common;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Instructors.Profile;

/// <summary>The proposal waiting for an admin; the form shows these values while it waits.</summary>
/// <param name="RowVersion">The request's version: the form posts it back as RequestRowVersion.</param>
public sealed record MyPendingProfileChangeDto(InstructorProfileText Proposed, DateTime SubmittedAtUtc, byte[] RowVersion);

/// <summary>The admin's last decision when it was a rejection and nothing is pending since.</summary>
public sealed record MyRejectedProfileChangeDto(string? Reason, DateTime? ReviewedAtUtc);

/// <param name="Live">The approved text public pages show.</param>
public sealed record MyInstructorProfileDto(InstructorProfileText Live, string? PhotoUrl)
{
    /// <summary>The profile's EditVersion when read: the form posts it back as RowVersion.</summary>
    public byte[]? RowVersion { get; init; }

    public MyPendingProfileChangeDto? Pending { get; init; }

    public MyRejectedProfileChangeDto? LastRejection { get; init; }
}

public sealed record GetMyInstructorProfileQuery : IQuery<MyInstructorProfileDto?>;

public sealed class GetMyInstructorProfileQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : IQueryHandler<GetMyInstructorProfileQuery, MyInstructorProfileDto?>
{
    public async ValueTask<MyInstructorProfileDto?> Handle(GetMyInstructorProfileQuery request, CancellationToken ct)
    {
        var uid = currentUser.UserId ?? string.Empty;
        var profile = await dbContext.InstructorProfiles
            .AsNoTracking()
            .Where(i => i.ApplicationUserId == uid)
            .Select(p => new
            {
                p.Id,
                Live = new InstructorProfileText(p.FullNameEn, p.FullNameAr, p.TitleEn, p.TitleAr,
                    p.BioSummaryEn, p.BioSummaryAr, p.BioFullEn, p.BioFullAr),
                p.PhotoUrl,
                p.EditVersion
            })
            .FirstOrDefaultAsync(ct);
        if (profile is null)
            return null;

        // The latest request of this profile only (resolved from the signed-in account, never from a posted id).
        var latest = await dbContext.InstructorProfileChangeRequests
            .AsNoTracking()
            .Where(r => r.InstructorProfileId == profile.Id)
            .OrderByDescending(r => r.Status == ProfileChangeStatus.Pending)
            .ThenByDescending(r => r.ReviewedAtUtc ?? r.SubmittedAtUtc).ThenByDescending(r => r.Id)
            .Select(r => new
            {
                r.Status,
                Proposed = new InstructorProfileText(r.FullNameEn, r.FullNameAr, r.TitleEn, r.TitleAr,
                    r.BioSummaryEn, r.BioSummaryAr, r.BioFullEn, r.BioFullAr),
                r.SubmittedAtUtc,
                r.RowVersion,
                r.RejectionReason,
                r.ReviewedAtUtc
            })
            .FirstOrDefaultAsync(ct);

        return new MyInstructorProfileDto(profile.Live, profile.PhotoUrl)
        {
            RowVersion = profile.EditVersion.ToByteArray(),
            Pending = latest is { Status: ProfileChangeStatus.Pending }
                ? new MyPendingProfileChangeDto(latest.Proposed, latest.SubmittedAtUtc, latest.RowVersion)
                : null,
            LastRejection = latest is { Status: ProfileChangeStatus.Rejected }
                ? new MyRejectedProfileChangeDto(latest.RejectionReason, latest.ReviewedAtUtc)
                : null
        };
    }
}

/// <param name="RowVersion">The profile's EditVersion the form was opened with (an admin's direct edit since then refuses the save).</param>
/// <param name="RequestRowVersion">The pending request's RowVersion the form was opened with; null when nothing was pending.
/// A save from another tab, or an admin decision, since then refuses the save.</param>
public sealed record SaveMyInstructorProfileCommand(
    string FullNameEn, string FullNameAr,
    string TitleEn, string TitleAr,
    string BioSummaryEn, string BioSummaryAr,
    string BioFullEn, string BioFullAr,
    byte[]? RowVersion,
    byte[]? RequestRowVersion) : ICommand<SaveMyInstructorProfileResult>;

public enum SaveMyInstructorProfileOutcome
{
    /// <summary>A new or replaced proposal is waiting for an admin.</summary>
    Submitted,
    /// <summary>The save equals the live profile: the pending proposal was withdrawn.</summary>
    Withdrawn,
    /// <summary>The save equals the live profile and nothing was pending.</summary>
    Unchanged,
    /// <summary>A first save equal to the default text: the profile was created with it and nothing waits for review.</summary>
    Created
}

/// <summary>
/// The live text never changes here (a first save only creates the profile with the default text);
/// <see cref="ICommandOutcome.Changed"/> is false only when nothing at all was written.
/// </summary>
public sealed record SaveMyInstructorProfileResult(SaveMyInstructorProfileOutcome Outcome) : ICommandOutcome
{
    public bool Changed => Outcome != SaveMyInstructorProfileOutcome.Unchanged;
}

public sealed class SaveMyInstructorProfileCommandValidator : AbstractValidator<SaveMyInstructorProfileCommand>
{
    public SaveMyInstructorProfileCommandValidator()
    {
        RuleFor(x => x.FullNameEn).NotEmpty().MaximumLength(InstructorProfileLimits.FullNameMax).PersonName();
        RuleFor(x => x.FullNameAr).NotEmpty().MaximumLength(InstructorProfileLimits.FullNameMax).PersonName();
        RuleFor(x => x.TitleEn).NotEmpty().MaximumLength(InstructorProfileLimits.TitleMax).NoBidiControls();
        RuleFor(x => x.TitleAr).NotEmpty().MaximumLength(InstructorProfileLimits.TitleMax).NoBidiControls();
        RuleFor(x => x.BioSummaryEn).NotEmpty().MinimumLength(InstructorProfileLimits.BioSummaryMin).MaximumLength(InstructorProfileLimits.BioSummaryMax).NoBidiControls();
        RuleFor(x => x.BioSummaryAr).NotEmpty().MinimumLength(InstructorProfileLimits.BioSummaryMin).MaximumLength(InstructorProfileLimits.BioSummaryMax).NoBidiControls();
        RuleFor(x => x.BioFullEn).MaximumLength(InstructorProfileLimits.BioFullMax).NoBidiControls();
        RuleFor(x => x.BioFullAr).MaximumLength(InstructorProfileLimits.BioFullMax).NoBidiControls();
    }
}

public sealed class SaveMyInstructorProfileCommandHandler(IAppDbContext dbContext, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<SaveMyInstructorProfileCommand, SaveMyInstructorProfileResult>
{
    public async ValueTask<SaveMyInstructorProfileResult> Handle(SaveMyInstructorProfileCommand r, CancellationToken ct)
    {
        var uid = currentUser.UserId;
        if (string.IsNullOrWhiteSpace(uid))
            throw new UnauthorizedAccessException("Saving an instructor profile needs a signed-in account.");
        // The Instructor role itself, not the area policy (an admin passes that): an admin without the role must not
        // create a profile here, nor send a proposal they could then approve themselves.
        if (!currentUser.IsInRole(AppRoles.Instructor))
            throw new NotFoundException("InstructorProfile", uid);

        var proposed = InstructorProfileText.FromForm(
            r.FullNameEn, r.FullNameAr, r.TitleEn, r.TitleAr, r.BioSummaryEn, r.BioSummaryAr, r.BioFullEn, r.BioFullAr);
        var now = clock.GetUtcNow().UtcDateTime;

        var profile = await dbContext.InstructorProfiles.FirstOrDefaultAsync(i => i.ApplicationUserId == uid, ct);
        var outcome = profile is null
            ? await CreateFirstProfileAsync(uid, proposed, now, ct)
            : await ProposeOnExistingAsync(profile, proposed, r, now, ct);
        if (outcome == SaveMyInstructorProfileOutcome.Unchanged)
            return new SaveMyInstructorProfileResult(outcome);

        try
        {
            await dbContext.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex is not DbUpdateConcurrencyException)
        {
            // Two first saves at once: the unique indexes (one profile per account, one pending request per profile)
            // keep one; the other is answered like a stale form instead of an error page.
            if (await AnotherSaveFinishedFirstAsync(uid, ct))
                throw new DbUpdateConcurrencyException("Another save of this profile finished first.", ex);
            throw;
        }

        return new SaveMyInstructorProfileResult(outcome);
    }

    /// <summary>
    /// No profile yet: a profile with the neutral default text (never the account's name or email) goes live, and
    /// what the instructor wrote waits for an admin like any other proposal.
    /// </summary>
    private async Task<SaveMyInstructorProfileOutcome> CreateFirstProfileAsync(
        string uid, InstructorProfileText proposed, DateTime now, CancellationToken ct)
    {
        var defaults = InstructorProfileDefaults.Text;
        var profile = new InstructorProfile(
            defaults.FullNameEn, defaults.FullNameAr, defaults.TitleEn, defaults.TitleAr,
            defaults.BioSummaryEn, defaults.BioSummaryAr, defaults.BioFullEn, defaults.BioFullAr,
            photoUrl: null, uid);
        await dbContext.InstructorProfiles.AddAsync(profile, ct);
        if (proposed == defaults)
            return SaveMyInstructorProfileOutcome.Created;

        await dbContext.InstructorProfileChangeRequests.AddAsync(new InstructorProfileChangeRequest(profile.Id, proposed, now), ct);
        return SaveMyInstructorProfileOutcome.Submitted;
    }

    /// <summary>Upserts, withdraws or skips the one pending proposal of an existing profile; the profile itself is not modified.</summary>
    private async Task<SaveMyInstructorProfileOutcome> ProposeOnExistingAsync(
        InstructorProfile profile, InstructorProfileText proposed, SaveMyInstructorProfileCommand r, DateTime now, CancellationToken ct)
    {
        // This only checks the form was opened on the current live text.
        dbContext.ExpectRowVersion(profile, r.RowVersion);

        var pending = await dbContext.InstructorProfileChangeRequests
            .FirstOrDefaultAsync(x => x.InstructorProfileId == profile.Id && x.Status == ProfileChangeStatus.Pending, ct);
        var equalsLive = proposed == profile.CurrentText();
        if (pending is null)
        {
            if (r.RequestRowVersion is { Length: > 0 })
                // The form was opened on a proposal that has been decided or withdrawn since.
                throw new DbUpdateConcurrencyException("The pending profile change was decided after the form was opened.");
            if (equalsLive)
                return SaveMyInstructorProfileOutcome.Unchanged;

            await dbContext.InstructorProfileChangeRequests.AddAsync(new InstructorProfileChangeRequest(profile.Id, proposed, now), ct);
            return SaveMyInstructorProfileOutcome.Submitted;
        }

        dbContext.ExpectRowVersion(pending, r.RequestRowVersion);
        if (equalsLive)
        {
            dbContext.InstructorProfileChangeRequests.Remove(pending);
            return SaveMyInstructorProfileOutcome.Withdrawn;
        }

        pending.Resubmit(proposed, now);
        return SaveMyInstructorProfileOutcome.Submitted;
    }

    private async Task<bool> AnotherSaveFinishedFirstAsync(string uid, CancellationToken ct)
    {
        var storedProfileId = await dbContext.InstructorProfiles.AsNoTracking()
            .Where(p => p.ApplicationUserId == uid)
            .Select(p => (Guid?)p.Id)
            .FirstOrDefaultAsync(ct);
        if (storedProfileId is null)
            return false;
        var ours = dbContext.InstructorProfiles.Local.FirstOrDefault(p => p.ApplicationUserId == uid);
        return ours is null || ours.Id != storedProfileId
            || await dbContext.InstructorProfileChangeRequests.AsNoTracking()
                .AnyAsync(x => x.InstructorProfileId == storedProfileId && x.Status == ProfileChangeStatus.Pending, ct);
    }
}
