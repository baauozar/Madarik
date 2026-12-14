using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Entities;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.StudyWeek;

// The "This week" card on the student home. A study day is a UTC day (site clock; no per-user time
// zone is stored) with at least one lesson completed (a LectureCompletion row). The window is the last seven
// UTC days ending today, rolling, so no week-start rule differs between languages. Private: only the student's own data.

/// <param name="Date">The UTC day.</param>
public sealed record StudyDayDto(DateOnly Date, bool Studied, bool IsToday);

/// <param name="GoalDays">3 to 7 study days in the last seven days (default 3).</param>
/// <param name="StudyDays">Study days in the window, today included.</param>
/// <param name="Days">The seven days, oldest first, ending today.</param>
/// <param name="DaysInARow">The current run of study days ending today or yesterday; show "N days in a row" only from 2.</param>
/// <param name="StudiedToday">False with a run above 0: yesterday's run is still alive ("Study today to keep it going").</param>
/// <param name="HasEverStudied">False: the encouraging empty state ("Start today"), never a shaming message.</param>
public sealed record StudyWeekDto(
    int GoalDays,
    int StudyDays,
    IReadOnlyList<StudyDayDto> Days,
    int DaysInARow,
    bool StudiedToday,
    bool HasEverStudied)
{
    public bool GoalReached => StudyDays >= GoalDays;
    public int DaysToGoal => Math.Max(0, GoalDays - StudyDays);
}

public sealed record GetMyStudyWeekQuery : IQuery<StudyWeekDto>;

public sealed class GetMyStudyWeekQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser, TimeProvider clock)
    : IQueryHandler<GetMyStudyWeekQuery, StudyWeekDto>
{
    /// <summary>How far back a run is counted: a longer run shows as this many days.</summary>
    public const int RunHorizonDays = 366;

    public async ValueTask<StudyWeekDto> Handle(GetMyStudyWeekQuery request, CancellationToken ct)
    {
        var userId = currentUser.UserId ?? string.Empty;
        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var horizon = today.AddDays(-RunHorizonDays).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

        var goal = await dbContext.StudyGoals.AsNoTracking()
            .Where(g => g.StudentUserId == userId)
            .Select(g => (int?)g.DaysPerWeek)
            .FirstOrDefaultAsync(ct) ?? StudyGoal.DefaultDays;

        // Completions of live enrollments only: a refunded (removed) enrollment's lessons stop counting.
        var completedAt = await dbContext.LectureCompletions.AsNoTracking()
            .Where(c => c.CompletedAtUtc >= horizon &&
                        dbContext.Enrollments.Any(e => e.Id == c.EnrollmentId && e.StudentUserId == userId))
            .Select(c => c.CompletedAtUtc)
            .ToListAsync(ct);
        var studied = completedAt.Select(DateOnly.FromDateTime).ToHashSet();

        var hasEverStudied = studied.Count > 0 || await dbContext.LectureCompletions.AsNoTracking()
            .AnyAsync(c => dbContext.Enrollments.Any(e => e.Id == c.EnrollmentId && e.StudentUserId == userId), ct);

        var days = Enumerable.Range(0, 7)
            .Select(back => today.AddDays(back - 6))
            .Select(day => new StudyDayDto(day, studied.Contains(day), day == today))
            .ToList();

        return new StudyWeekDto(goal, days.Count(d => d.Studied), days, RunEndingOn(studied, today),
            studied.Contains(today), hasEverStudied);
    }

    /// <summary>Consecutive study days ending today, or ending yesterday when today has none yet (the run is still alive).</summary>
    public static int RunEndingOn(IReadOnlySet<DateOnly> studied, DateOnly today)
    {
        var day = studied.Contains(today) ? today : today.AddDays(-1);
        var run = 0;
        while (studied.Contains(day))
        {
            run++;
            day = day.AddDays(-1);
        }
        return run;
    }
}

/// <summary>Sets the weekly goal (3 to 7 study days); it applies at once to the current window.</summary>
public sealed record SetWeeklyGoalCommand(int GoalDays) : ICommand<bool>;

public sealed class SetWeeklyGoalCommandValidator : AbstractValidator<SetWeeklyGoalCommand>
{
    public SetWeeklyGoalCommandValidator()
        => RuleFor(x => x.GoalDays).InclusiveBetween(StudyGoal.MinDays, StudyGoal.MaxDays)
            .WithText("Val_WeeklyGoalRange", "Pick a number from 3 to 7.");
}

public sealed class SetWeeklyGoalCommandHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : ICommandHandler<SetWeeklyGoalCommand, bool>
{
    public async ValueTask<bool> Handle(SetWeeklyGoalCommand request, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        if (string.IsNullOrWhiteSpace(userId))
            return false;

        var goal = await dbContext.StudyGoals.FirstOrDefaultAsync(g => g.StudentUserId == userId, ct);
        if (goal is null)
            dbContext.StudyGoals.Add(new StudyGoal(userId, request.GoalDays));
        else if (goal.DaysPerWeek == request.GoalDays)
            return false;
        else
            goal.Change(request.GoalDays);

        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}
