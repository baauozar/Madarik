using Madarik.Application.Features.Dashboards.DTOs;
using Madarik.WebUI.Models.Components;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// The enrolment chart reads against a round value axis (0, half, a "nice" maximum whose half is a whole count) and
/// dates every seventh day counted back from today, so one busy day no longer flattens the rest into an unreadable
/// strip with two dates.
/// </summary>
public sealed class TrendChartAxisTests
{
    private static readonly DateOnly Today = new(2026, 12, 6);

    private static TrendChartViewModel Chart(params int[] counts)
        => new("trend", "Enrolments", EnrollmentTrend.Fill(Today, counts.Length,
            counts.Select((c, i) => (Day: Today.AddDays(i - counts.Length + 1), c)).ToDictionary(p => p.Day, p => p.c)));

    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 2)]
    [InlineData(2, 2)]
    [InlineData(3, 4)]
    [InlineData(4, 4)]
    [InlineData(7, 10)]
    [InlineData(11, 20)]
    [InlineData(21, 40)]
    [InlineData(41, 100)]
    [InlineData(240, 400)]
    [InlineData(401, 1000)]
    public void TheAxisMaximum_IsTheBusiestDayRoundedUpToTwoFourOrTenTimesAPowerOfTen(int busiest, int axisMax)
        => Assert.Equal(axisMax, Chart(0, busiest, 0).AxisMax);

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(3, 2)]
    [InlineData(7, 5)]
    [InlineData(30, 20)]
    public void TheMiddleGridline_IsAlwaysAWholeCount(int busiest, int mid)
        => Assert.Equal(mid, Chart(busiest).AxisMid);

    [Fact]
    public void BarHeights_AreAShareOfTheAxisMaximum_NotOfTheBusiestDay()
    {
        var chart = Chart(7, 3, 0);

        Assert.Equal(10, chart.AxisMax);
        Assert.Equal(["0.7", "0.3", "0"], chart.Points.Select(p => chart.Scale(p.Count)));
    }

    [Fact]
    public void ThirtyDays_AreDatedEverySeventhDayCountedBackFromToday()
    {
        var chart = Chart(new int[EnrollmentTrend.Days]);

        Assert.Equal([1, 8, 15, 22, 29], chart.TickIndexes);
        Assert.True(chart.IsToday(29));
        Assert.False(chart.IsToday(28));
        Assert.False(chart.IsTick(30));
    }

    [Fact]
    public void AShortSeries_AlwaysDatesToday()
    {
        Assert.Equal([2, 9], Chart(new int[10]).TickIndexes);
        Assert.Equal([0], Chart(4).TickIndexes);
    }

    [Fact]
    public void EverySecondTick_SitsOnTheLowerLine_AndTodayNever()
    {
        var chart = Chart(new int[EnrollmentTrend.Days]);

        Assert.Equal([8, 22], chart.TickIndexes.Where(chart.IsAltTick));
        Assert.False(chart.IsAltTick(29));
        Assert.False(chart.IsAltTick(5));   // not a tick at all
    }
}
