namespace Madarik.Application.Features.Dashboards.DTOs;

/// <summary>Number of enrollments on a single day (UTC).</summary>
public sealed record DailyCountDto(DateOnly Day, int Count);

public static class EnrollmentTrend
{
    /// <summary>The chart window on the admin and instructor dashboards.</summary>
    public const int Days = 30;

    /// <summary>
    /// Turns the counts of the days that have enrollments into a continuous series of <paramref name="days"/> days ending at <paramref name="lastDay"/>,
    /// with empty days as zero: a missing bar in the chart would suggest the day does not exist rather than that it had no enrollments.
    /// </summary>
    public static IReadOnlyList<DailyCountDto> Fill(DateOnly lastDay, int days, IReadOnlyDictionary<DateOnly, int> countsByDay)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(days, 1);
        return Enumerable.Range(0, days)
            .Select(i => lastDay.AddDays(i - days + 1))
            .Select(day => new DailyCountDto(day, countsByDay.TryGetValue(day, out var c) ? c : 0))
            .ToList();
    }
}
