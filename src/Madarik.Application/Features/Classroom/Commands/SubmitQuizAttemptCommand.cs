using FluentValidation;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Domain.Common;
using Madarik.Domain.Entities;
using Madarik.Domain.Exceptions;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Madarik.Application.Features.Classroom.Commands;

public sealed record SubmitQuizAttemptCommand(
    Guid CourseQuizId,
    string StudentUserId,
    IReadOnlyDictionary<Guid, int> Answers) : ICommand<QuizAttemptResult>;

/// <param name="CourseCompleted">This pass completed the course requirements now, so the certificate was issued.</param>
public sealed record QuizAttemptResult(int ScorePercentage, bool Passed, int PassingScorePercentage, bool CourseCompleted);

public sealed class SubmitQuizAttemptCommandValidator : AbstractValidator<SubmitQuizAttemptCommand>
{
    public SubmitQuizAttemptCommandValidator()
    {
        RuleFor(x => x.CourseQuizId).NotEqual(Guid.Empty);
        RuleFor(x => x.StudentUserId).NotEmpty();
        RuleFor(x => x.Answers).NotNull();
    }
}

public sealed class SubmitQuizAttemptCommandHandler(
    IAppDbContext dbContext,
    IClassroomAccess classroomAccess,
    IOptions<ClassroomOptions> classroomOptions,
    CourseCompletionService completion,
    TimeProvider clock,
    IRequestThrottle throttle)
    : ICommandHandler<SubmitQuizAttemptCommand, QuizAttemptResult>
{
    private static readonly TimeSpan SubmissionLock = TimeSpan.FromSeconds(15);

    public async ValueTask<QuizAttemptResult> Handle(SubmitQuizAttemptCommand request, CancellationToken ct)
    {
        // 1. The student must be enrolled in the course the quiz belongs to (IDOR protection)
        var enrollment = await classroomAccess.EnsureEnrolledByQuizAsync(request.StudentUserId, request.CourseQuizId, ct);

        // One submission at a time per (student, quiz): parallel requests used to read the same attempt count and get past the limit.
        var lockKey = $"quiz-submit:{request.CourseQuizId:N}:{request.StudentUserId}";
        var held = await throttle.TryLockAsync(lockKey, SubmissionLock, ct);
        if (!held.Acquired)
            throw new BusinessRuleException(
                "Your previous answer to this quiz is still being graded.",
                "إجابتك السابقة على هذا الاختبار ما زالت قيد التصحيح.");
        try
        {
            return await GradeAsync(request, enrollment, ct);
        }
        finally
        {
            await throttle.ReleaseAsync(lockKey, held.Holder, CancellationToken.None);
        }
    }

    private async Task<QuizAttemptResult> GradeAsync(SubmitQuizAttemptCommand request, Enrollment enrollment, CancellationToken ct)
    {

        var quiz = await dbContext.CourseQuizzes
            .AsNoTracking()
            .Include(q => q.Questions)
            .FirstOrDefaultAsync(q => q.Id == request.CourseQuizId, ct)
            ?? throw new NotFoundException(nameof(CourseQuiz), request.CourseQuizId);

        // 2. The attempt limit and the waiting period from settings (Classroom:MaxQuizAttempts / QuizCooldownSeconds)
        var options = classroomOptions.Value;
        var previousAttempts = await dbContext.QuizAttempts
            .AsNoTracking()
            .Where(a => a.CourseQuizId == quiz.Id && a.StudentUserId == request.StudentUserId)
            .OrderByDescending(a => a.AttemptedAtUtc)
            .Select(a => a.AttemptedAtUtc)
            .ToListAsync(ct);

        // The limit within a rolling window (Classroom:QuizAttemptWindowHours): a permanent limit would block anyone who used it up from the certificate forever.
        var window = TimeSpan.FromHours(options.QuizAttemptWindowHours);
        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var recent = previousAttempts.Where(t => t > nowUtc - window).ToList();
        if (recent.Count >= options.MaxQuizAttempts)
        {
            var hours = ArabicCount.HoursAfterPreposition(Math.Max(1, (int)Math.Ceiling((recent.Min() + window - nowUtc).TotalHours)));
            throw new BusinessRuleException(
                $"You have used all {options.MaxQuizAttempts} attempts for this quiz. You can try again in {hours.En}.",
                $"استخدمت كل المحاولات المتاحة لهذا الاختبار ({options.MaxQuizAttempts}). يمكنك المحاولة من جديد بعد {hours.Ar}.");
        }

        // The quiz's own wait wins; a quiz without one uses the site-wide setting.
        var cooldownSeconds = quiz.CooldownSeconds ?? options.QuizCooldownSeconds;
        if (cooldownSeconds > 0 && previousAttempts.Count > 0 &&
            (nowUtc - previousAttempts[0]).TotalSeconds < cooldownSeconds)
        {
            throw new BusinessRuleException(
                "Please wait before retrying this quiz.",
                "يرجى الانتظار قليلاً قبل إعادة محاولة الاختبار.");
        }

        // 3. Grading on the server only (we do not trust any score coming from the browser)
        var questions = quiz.Questions.ToList();
        if (questions.Count == 0)
        {
            // A quiz with no questions does not count toward the certificate (CourseCompletionGate), and is not shown as "passed".
            throw new BusinessRuleException(
                "This quiz has no questions yet.",
                "هذا الاختبار ليس فيه أسئلة بعد.");
        }

        var answers = request.Answers ?? new Dictionary<Guid, int>();
        var correct = questions.Count(q => answers.TryGetValue(q.Id, out var chosen) && chosen == q.CorrectOptionIndex);
        var score = (int)Math.Round(correct * 100.0 / questions.Count, MidpointRounding.AwayFromZero);
        var passed = score >= quiz.PassingScorePercentage;

        // The attempt, course completion and the certificate in one transaction: a failure of the second save used to leave the quiz passed and the course incomplete.
        var strategy = dbContext.Database.CreateExecutionStrategy();
        var completedNow = await strategy.ExecuteAsync(async () =>
        {
            dbContext.ResetTracking();
            await using var transaction = await dbContext.BeginTransactionIfSupportedAsync(ct);

            await dbContext.QuizAttempts.AddAsync(new QuizAttempt(quiz.Id, request.StudentUserId, score, passed, nowUtc), ct);
            await dbContext.SaveChangesAsync(ct);

            // 4. If this was the last quiz still missing and they have finished the lessons: the course is completed and the certificate is issued now
            var newlyCompleted = false;
            if (passed && !enrollment.IsCompleted && enrollment.ProgressPercentage >= 99 &&
                await CourseCompletionGate.AllQuizzesPassedAsync(dbContext, enrollment.CourseId, request.StudentUserId, ct))
            {
                var tracked = await dbContext.Enrollments
                    .Include(e => e.Course)
                    .FirstAsync(e => e.Id == enrollment.Id, ct);

                newlyCompleted = (await completion.RefreshAsync(tracked, ct)).NewlyCompleted;
                if (newlyCompleted)
                    await dbContext.SaveChangesAsync(ct);
            }

            if (transaction is not null)
                await transaction.CommitAsync(ct);
            return newlyCompleted;
        });

        return new QuizAttemptResult(score, passed, quiz.PassingScorePercentage, completedNow);
    }
}
