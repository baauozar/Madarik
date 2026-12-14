using Madarik.WebUI.Helpers;
using Xunit;

namespace Madarik.IntegrationTests.Web;

/// <summary>
/// The note and question forms show the time as "mm:ss" and the script posts seconds. A form sent before the script ran
/// posted "02:30", which bound to 0, so the note lost its moment. The server reads both, with the same clamp.
/// </summary>
public sealed class ClassroomTimestampsWithoutScriptTests
{
    [Theory]
    [InlineData("150", 150)]
    [InlineData("02:30", 150)]
    [InlineData("2:30", 150)]
    [InlineData(" 10:05 ", 605)]
    [InlineData("0:75", 0)]               // seconds above 59 are not a time
    [InlineData("12:75", 0)]
    [InlineData("12:59", 779)]
    [InlineData("75", 75)]                // plain seconds may be any size
    [InlineData("٠٢:٣٠", 150)]            // Arabic-Indic digits from an Arabic keyboard
    [InlineData("239:59", 14_399)]
    [InlineData("240:01", VideoTimestamp.MaxSeconds)]   // clamped to four hours
    [InlineData("99999", VideoTimestamp.MaxSeconds)]
    [InlineData("", 0)]
    [InlineData(null, 0)]
    [InlineData("-5", 0)]
    [InlineData("abc", 0)]
    [InlineData("1:2:3", 0)]
    [InlineData("1:60:00", 0)]            // minutes above 59 in h:mm:ss are not a time
    [InlineData("99:00:00", VideoTimestamp.MaxSeconds)]
    [InlineData("1000:00", 0)]            // more than three minute digits: not a time the field accepts
    [InlineData("१२", 0)]                 // other scripts' digits are refused, never a parse error
    public void TheTimeField_IsReadAsMinutesAndSecondsOrPlainSeconds(string? posted, int seconds)
        => Assert.Equal(seconds, VideoTimestamp.ToSeconds(posted));
}
