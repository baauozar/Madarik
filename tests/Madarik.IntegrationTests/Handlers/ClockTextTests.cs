using Madarik.Domain.Common;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

public sealed class ClockTextTests
{
    [Theory]
    [InlineData(0, "00:00")]
    [InlineData(340, "05:40")]
    [InlineData(3599, "59:59")]
    [InlineData(3600, "1:00:00")]
    [InlineData(4272, "1:11:12")]
    [InlineData(-5, "00:00")]
    public void VideoPositions_ReadAsAClock_WithHoursFromTheFirstHour(int seconds, string expected)
        => Assert.Equal(expected, ClockText.FromSeconds(seconds));

    [Theory]
    [InlineData(0)]
    [InlineData(340)]
    [InlineData(3600)]
    [InlineData(4272)]
    public void TheClockShown_IsReadBackToTheSameSeconds(int seconds)
        => Assert.Equal(seconds, Madarik.WebUI.Helpers.VideoTimestamp.ToSeconds(ClockText.FromSeconds(seconds)));
}
