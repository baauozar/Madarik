using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Common;
using Madarik.Domain.Entities;
using Madarik.Domain.Exceptions;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Classroom.Commands;

public sealed record CompleteLectureCommand(
    string StudentUserId,
    string StudentEmail,
    Guid EnrollmentId,
    Guid CourseLectureId,
    int LastWatchedSecond,
    int PlayerDurationSeconds = 0) : ICommand<CompleteLectureResult>;

/// <param name="AwaitingQuizzes">Finished all lessons but the certificate is on hold until they pass the section quizzes.</param>
public sealed record CompleteLectureResult(int ProgressPercentage, bool CourseCompleted, bool AwaitingQuizzes);

public sealed class CompleteLectureCommandValidator : AbstractValidator<CompleteLectureCommand>
{
    public CompleteLectureCommandValidator()
    {
        RuleFor(x => x.StudentUserId).NotEmpty();
        RuleFor(x => x.EnrollmentId).NotEqual(Guid.Empty);
        RuleFor(x => x.CourseLectureId).NotEqual(Guid.Empty);
    }
}

public sealed class CompleteLectureCommandHandler(
    IAppDbContext dbContext,
    IClassroomAccess classroomAccess,
    CourseCompletionService completion)
    : ICommandHandler<CompleteLectureCommand, CompleteLectureResult>
{
    private const int MaxAllowedWatchHintSeconds = 14_400;
    public const double WatchShareRequired = 0.8;

    public async ValueTask<CompleteLectureResult> Handle(CompleteLectureCommand request, CancellationToken ct)
    {
        // Two saves (the completion record, then progress and the certificate with its email) in one transaction: a failure of the second used to leave a completed lesson
        // with an old progress percentage and no certificate. The first save is needed because RefreshAsync counts completions from the database.
        var strategy = dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            dbContext.ResetTracking();
            await using var transaction = await dbContext.BeginTransactionIfSupportedAsync(ct);
            var result = await CompleteAsync(request, ct);
            if (transaction is not null)
                await transaction.CommitAsync(ct);
            return result;
        });
    }

    private async Task<CompleteLectureResult> CompleteAsync(CompleteLectureCommand request, CancellationToken ct)
    {
        var enrollment = await classroomAccess.EnsureEnrolledByEnrollmentAsync(
            request.StudentUserId,
            request.EnrollmentId,
            request.CourseLectureId,
            ct);

        int boundedHintSeconds = Math.Clamp(request.LastWatchedSecond, 0, MaxAllowedWatchHintSeconds);

        var existingCompletion = enrollment.CompletedLectures
            .FirstOrDefault(lc => lc.CourseLectureId == request.CourseLectureId);

        if (existingCompletion is null)
        {
            await EnsureLectureUnlockedAsync(enrollment, request.CourseLectureId, ct);

            // Watch evidence (a decision of the project owner): 80% of the lesson's duration as real playback seconds the browser read from the player
            // and the server capped by real time (LectureWatchProgress), not the page position or the number sent with the request.
            // A lesson with no duration read is exempt.
            var lecture = await dbContext.CourseLectures.AsNoTracking()
                .FirstOrDefaultAsync(l => l.Id == request.CourseLectureId, ct);
            if (lecture?.DurationSeconds() is int typedSeconds)
            {
                var durationSeconds = EffectiveDurationSeconds(typedSeconds, request.PlayerDurationSeconds);
                var required = (int)Math.Ceiling(durationSeconds * WatchShareRequired);
                var watched = await dbContext.LectureWatchProgress.AsNoTracking()
                    .Where(p => p.EnrollmentId == enrollment.Id && p.CourseLectureId == request.CourseLectureId)
                    .Select(p => p.PlayedSeconds)
                    .FirstOrDefaultAsync(ct);
                if (watched < required)
                {
                    var minutesLeft = Math.Max(1, (int)Math.Ceiling((required - watched) / 60.0));
                    var minutesAr = ArabicCount.Pick(minutesLeft, "دقيقة واحدة", "دقيقتان", $"{minutesLeft} دقائق", $"{minutesLeft} دقيقة");
                    throw new BusinessRuleException(
                        $"Watch at least 80% of this lesson before marking it complete (about {minutesLeft} min left).",
                        $"شاهد 80% من الدرس على الأقل قبل تعليمه كمكتمل (الوقت المتبقي تقريباً: {minutesAr}).");
                }
            }

            var newCompletion = new LectureCompletion(enrollment.Id, request.CourseLectureId, boundedHintSeconds);
            await dbContext.LectureCompletions.AddAsync(newCompletion, ct);
            try
            {
                await dbContext.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                // Double click on "Complete": the other request recorded the completion before us (unique index), so this is not an error. It used to return 500.
                dbContext.LectureCompletions.Entry(newCompletion).State = EntityState.Detached;
                if (!await CompletionExistsAsync(enrollment.Id, request.CourseLectureId, ct))
                    throw;
            }
        }
        else
        {
            existingCompletion.UpdateWatchPosition(boundedHintSeconds);
        }

        var outcome = await completion.RefreshAsync(enrollment, ct, request.StudentEmail);
        await dbContext.SaveChangesAsync(ct);
        return new CompleteLectureResult(outcome.ProgressPercentage, outcome.IsCompleted, outcome.LecturesDone && !outcome.IsCompleted);
    }

    /// <summary>
    /// The duration the 80% is taken from. A typed duration rounded up to the minute can be longer than the video itself
    /// (a 47-second video typed as 1:00): a student who watched it all could then never finish. The length the player
    /// reports wins when it is shorter, by at most <see cref="PlayerDurationSlackSeconds"/>, so a forged small number
    /// lowers the bar by at most that rounding. A wrong typed duration is fixed in the course editor, not by the student.
    /// </summary>
    public static int EffectiveDurationSeconds(int typedSeconds, int playerSeconds)
        => playerSeconds > 0
            ? Math.Min(typedSeconds, Math.Max(playerSeconds, typedSeconds - PlayerDurationSlackSeconds))
            : typedSeconds;

    /// <summary>How much shorter than the typed duration the player's length may make a lesson: one rounded-up minute.</summary>
    public const int PlayerDurationSlackSeconds = 60;

    /// <summary>A course with a mandatory order: a lesson cannot be completed before the ones before it (the same rule as the classroom).</summary>
    private async Task EnsureLectureUnlockedAsync(Enrollment enrollment, Guid lectureId, CancellationToken ct)
    {
        var course = await dbContext.Courses.AsNoTracking()
            .Include(c => c.Sections).ThenInclude(s => s.Lectures)
            .FirstOrDefaultAsync(c => c.Id == enrollment.CourseId, ct);
        if (course is not { SequentialLectures: true })
            return;

        var completed = enrollment.CompletedLectures.Select(lc => lc.CourseLectureId).ToHashSet();
        if (course.LockedLectureIds(completed).Contains(lectureId))
            throw new BusinessRuleException(
                "Complete the earlier lessons first: this course opens its lessons in order.",
                "أكمل الدروس السابقة أولاً: هذه الدورة تفتح دروسها بالترتيب.");
    }

    private Task<bool> CompletionExistsAsync(Guid enrollmentId, Guid lectureId, CancellationToken ct)
        => dbContext.LectureCompletions.AsNoTracking()
            .AnyAsync(lc => lc.EnrollmentId == enrollmentId && lc.CourseLectureId == lectureId, ct);
}
