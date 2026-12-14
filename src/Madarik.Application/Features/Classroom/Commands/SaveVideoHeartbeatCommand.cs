using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Entities;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Classroom.Commands;

/// <param name="PositionSeconds">The player's current position (for resuming only, not counted as watching).</param>
/// <param name="PlayedSeconds">Seconds of actual playback since the previous beat, as the browser read them from the player.</param>
/// <returns>The lesson's played seconds on record after this beat (what the completion check reads), or null when a
/// concurrent first beat won and this one was dropped. The classroom shows this total so its bar matches the server.</returns>
public sealed record SaveVideoHeartbeatCommand(
    Guid EnrollmentId,
    Guid CourseLectureId,
    string StudentUserId,
    int PositionSeconds,
    int PlayedSeconds) : ICommand<int?>;

public sealed class SaveVideoHeartbeatCommandValidator : AbstractValidator<SaveVideoHeartbeatCommand>
{
    public SaveVideoHeartbeatCommandValidator()
    {
        RuleFor(x => x.EnrollmentId).NotEqual(Guid.Empty);
        RuleFor(x => x.CourseLectureId).NotEqual(Guid.Empty);
        RuleFor(x => x.StudentUserId).NotEmpty();
        RuleFor(x => x.PositionSeconds).InclusiveBetween(0, 14_400);
        RuleFor(x => x.PlayedSeconds).InclusiveBetween(0, 14_400);
    }
}

public sealed class SaveVideoHeartbeatCommandHandler(
    IAppDbContext dbContext,
    IClassroomAccess classroomAccess,
    TimeProvider clock)
    : ICommandHandler<SaveVideoHeartbeatCommand, int?>
{
    public async ValueTask<int?> Handle(SaveVideoHeartbeatCommand request, CancellationToken ct)
    {
        var enrollment = await classroomAccess.EnsureEnrolledByEnrollmentAsync(
            request.StudentUserId,
            request.EnrollmentId,
            request.CourseLectureId,
            ct);

        var lecture = await dbContext.CourseLectures.AsNoTracking()
            .FirstOrDefaultAsync(l => l.Id == request.CourseLectureId, ct);
        var duration = lecture?.DurationSeconds();

        // Watch evidence from the player itself (LectureWatchProgress): playback seconds are capped by the real time between beats.
        var progress = await dbContext.LectureWatchProgress
            .FirstOrDefaultAsync(p => p.EnrollmentId == enrollment.Id && p.CourseLectureId == request.CourseLectureId, ct);
        if (progress is null)
        {
            progress = new LectureWatchProgress(enrollment.Id, request.CourseLectureId);
            await dbContext.LectureWatchProgress.AddAsync(progress, ct);
        }

        progress.RecordBeat(request.PlayedSeconds, request.PositionSeconds, clock.GetUtcNow().UtcDateTime, duration);

        // The resume position on the recording and the completion record stay as they were (the student dashboard and "continue where you stopped").
        enrollment.UpdateWatchPosition(request.CourseLectureId, progress.LastPositionSecond);
        var completion = await dbContext.LectureCompletions
            .FirstOrDefaultAsync(lc => lc.EnrollmentId == enrollment.Id && lc.CourseLectureId == request.CourseLectureId, ct);
        completion?.UpdateWatchPosition(progress.LastPositionSecond);

        try
        {
            await dbContext.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Two concurrent first beats (unique index): the other created the record, and this beat is lost harmlessly.
            return null;
        }
        return progress.PlayedSeconds;
    }
}
