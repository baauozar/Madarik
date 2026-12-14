using System.Globalization;
using System.Text.RegularExpressions;
using Madarik.Domain.Common;

namespace Madarik.WebUI.Helpers;

/// <summary>
/// The note and question time fields show "mm:ss". classroom.js turns them into whole seconds before posting, but a
/// form sent before the script ran (or without it) posts the "mm:ss" text itself, which an int parameter bound to 0
/// and so pinned the note to the start of the video. The server reads both forms with the same rule as the script
/// (<c>toSeconds</c> in Scripts/classroom.js).
/// </summary>
public static partial class VideoTimestamp
{
    /// <summary>The longest video the classroom accepts a position in (4 hours).</summary>
    public const int MaxSeconds = 14_400;

    // [0-9], not \d: \d also matches other scripts' digits, which int.Parse refuses.
    [GeneratedRegex(@"^\s*(?:([0-9]{1,3}):)?([0-9]{1,5})\s*$")]
    private static partial Regex Pattern();

    [GeneratedRegex(@"^\s*([0-9]{1,2}):([0-9]{2}):([0-9]{2})\s*$")]
    private static partial Regex HoursPattern();

    /// <summary>"mm:ss" (seconds 00-59) or plain seconds, clamped to 0..<see cref="MaxSeconds"/>; anything else, including "12:75", is 0 (the start).</summary>
    public static int ToSeconds(string? text)
    {
        // "1:11:12": the clock the page shows from an hour on (ClockText); two-digit minutes and seconds, nothing else.
        var hours = HoursPattern().Match(WesternDigits.Normalize(text ?? string.Empty));
        if (hours.Success)
        {
            var m = int.Parse(hours.Groups[2].Value, CultureInfo.InvariantCulture);
            var sec = int.Parse(hours.Groups[3].Value, CultureInfo.InvariantCulture);
            return m > 59 || sec > 59 ? 0 : Math.Clamp(int.Parse(hours.Groups[1].Value, CultureInfo.InvariantCulture) * 3600 + m * 60 + sec, 0, MaxSeconds);
        }
        var match = Pattern().Match(WesternDigits.Normalize(text ?? string.Empty));
        if (!match.Success)
            return 0;
        var minutes = match.Groups[1].Success ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
        var seconds = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        // "12:75" is not a time: the seconds part of mm:ss stops at 59 (plain seconds, with no colon, may be any size).
        if (match.Groups[1].Success && seconds > 59)
            return 0;
        return Math.Clamp(minutes * 60 + seconds, 0, MaxSeconds);
    }
}
