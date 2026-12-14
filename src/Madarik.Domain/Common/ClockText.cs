namespace Madarik.Domain.Common;

/// <summary>A position in a video as a clock: 05:40 under an hour, 1:11:12 from an hour on (never 71:12).</summary>
public static class ClockText
{
    public static string FromSeconds(int seconds)
    {
        var s = Math.Max(0, seconds);
        return s >= 3600
            ? $"{s / 3600}:{s % 3600 / 60:D2}:{s % 60:D2}"
            : $"{s / 60:D2}:{s % 60:D2}";
    }
}
