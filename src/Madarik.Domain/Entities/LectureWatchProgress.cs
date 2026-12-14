using Madarik.Domain.Common;

namespace Madarik.Domain.Entities;

/// <summary>
/// Evidence of watching each lesson on record: the seconds the player actually played (from YouTube/Vimeo through postMessage)
/// and the last position to resume from. The server does not accept more played seconds than twice the real time elapsed between two beats
/// (2x speed as the upper limit), so a tab left open without playing adds nothing, and jumping to the end of the video does not count as watching.
/// </summary>
public sealed class LectureWatchProgress : BaseEntity
{
    /// <summary>The highest playback speed that is counted (YouTube and Vimeo allow 2x).</summary>
    public const double MaxPlaybackRate = 2.0;

    /// <summary>The most a single beat can add, however long the gap before it was.</summary>
    public const int MaxCreditPerBeatSeconds = 120;

    /// <summary>The first beat has no earlier time to measure against; it is accepted up to this limit (a little more than the 30-second interval).</summary>
    public const int FirstBeatAllowanceSeconds = 40;

    public Guid EnrollmentId { get; private set; }
    public Guid CourseLectureId { get; private set; }

    /// <summary>The total of video seconds actually played (natural progress, no jumps).</summary>
    public int PlayedSeconds { get; private set; }

    public int LastPositionSecond { get; private set; }
    public DateTime? LastBeatAtUtc { get; private set; }

    private LectureWatchProgress() { } // EF Core

    public LectureWatchProgress(Guid enrollmentId, Guid courseLectureId)
    {
        EnrollmentId = enrollmentId;
        CourseLectureId = courseLectureId;
    }

    /// <summary>
    /// Records a beat: <paramref name="reportedPlayedSeconds"/> is the seconds played since the previous beat as the browser counted them from the player,
    /// and the server caps them by the real elapsed time. Returns the seconds that were accepted.
    /// </summary>
    public int RecordBeat(int reportedPlayedSeconds, int positionSecond, DateTime nowUtc, int? durationSeconds)
    {
        var allowance = LastBeatAtUtc is DateTime last
            ? (int)Math.Floor(Math.Max(0, (nowUtc - last).TotalSeconds) * MaxPlaybackRate)
            : FirstBeatAllowanceSeconds;

        var credited = Math.Clamp(reportedPlayedSeconds, 0, Math.Min(allowance, MaxCreditPerBeatSeconds));

        // Watching again does not exceed the lesson duration; a lesson with no readable duration is capped by the player's general ceiling.
        var ceiling = durationSeconds is > 0 ? durationSeconds.Value : 14_400;
        PlayedSeconds = Math.Min(ceiling, PlayedSeconds + credited);
        LastPositionSecond = Math.Clamp(positionSecond, 0, ceiling);
        LastBeatAtUtc = nowUtc;
        return credited;
    }
}
