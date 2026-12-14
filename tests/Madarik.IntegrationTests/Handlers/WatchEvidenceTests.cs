using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Security;
using Madarik.Application.Features.Classroom.Commands;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Domain.Exceptions;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>
/// Completing a lesson needs 80% of its length in seconds actually played by the player, capped by the server using real time
/// between beats: leaving the tab open, jumping to the end of the video, or sending back-to-back beats is not enough.
/// </summary>
public sealed class WatchEvidenceTests
{
    private static FakeTimeProvider NewClock() => new(DateTimeOffset.Parse("2026-11-28T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture));

    private static SaveVideoHeartbeatCommand Beat(Enrollment e, CourseLecture l, int position, int played)
        => new(e.Id, l.Id, "student", position, played);

    private static TestUser Student() => new("student", AppRoles.Student) { Email = "student@test.local", DisplayName = "Student" };

    private static async Task<(AppDbContext Db, Enrollment Enrollment, CourseLecture Lecture)> SeedAsync(string duration)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"Watch_{Guid.NewGuid():N}").Options);
        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructor = new InstructorProfile("I", "م", "T", "ل", "B", "ن", "B", "ن", "/i.jpg", "instructor-id");
        var course = new Course("Course", "دورة", "course", "Valid description here.", "وصف صالح هنا.",
            0m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published);
        var section = new CourseSection(course.Id, "S", "ق", 1);
        var lecture = new CourseLecture(section.Id, "L", "د", duration, 1, false);
        var enrollment = new Enrollment("student", "Student", course.Id);
        db.AddRange(category, instructor, course, section, lecture, enrollment);
        await db.SaveChangesAsync();
        return (db, enrollment, lecture);
    }

    private static CompleteLectureCommand Complete(Enrollment e, CourseLecture l, int hint = 14_400)
        => new("student", "student@test.local", e.Id, l.Id, hint);

    [Fact]
    public async Task CompletingWithoutWatching_IsRefused_EvenWithAHugeClientHint()
    {
        var (db, enrollment, lecture) = await SeedAsync("10:00");
        var access = new ClassroomAccessService(db, Student());

        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            new CompleteLectureCommandHandler(db, access, TestCompletion.For(db)).Handle(Complete(enrollment, lecture), default).AsTask());
    }

    [Fact]
    public async Task AfterEnoughRealPlayback_CompletionWorks()
    {
        var (db, enrollment, lecture) = await SeedAsync("05:00");
        var access = new ClassroomAccessService(db, Student());
        var clock = NewClock();
        var heartbeat = new SaveVideoHeartbeatCommandHandler(db, access, clock);

        // 30-second beats, each reporting 30 s played: 8 beats = 240 s = 80% of 300.
        for (var position = 30; position <= 240; position += 30)
        {
            clock.Advance(TimeSpan.FromSeconds(30));
            await heartbeat.Handle(Beat(enrollment, lecture, position, 30), default);
        }

        Assert.Equal(240, (await db.LectureWatchProgress.AsNoTracking().SingleAsync()).PlayedSeconds);
        var result = await new CompleteLectureCommandHandler(db, access, TestCompletion.For(db)).Handle(Complete(enrollment, lecture, 240), default);
        Assert.True(result.ProgressPercentage > 0);
    }

    [Fact]
    public async Task OpenTabWithoutPlayback_AddsNothing_AndCompletionIsRefused()
    {
        var (db, enrollment, lecture) = await SeedAsync("05:00");
        var access = new ClassroomAccessService(db, Student());
        var clock = NewClock();
        var heartbeat = new SaveVideoHeartbeatCommandHandler(db, access, clock);

        // The tab stays open for 10 minutes but the player never plays.
        for (var i = 0; i < 20; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(30));
            await heartbeat.Handle(Beat(enrollment, lecture, 0, 0), default);
        }

        Assert.Equal(0, (await db.LectureWatchProgress.AsNoTracking().SingleAsync()).PlayedSeconds);
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            new CompleteLectureCommandHandler(db, access, TestCompletion.For(db)).Handle(Complete(enrollment, lecture), default).AsTask());
    }

    [Fact]
    public async Task SeekingToTheEnd_MovesTheResumePosition_ButIsNotViewing()
    {
        var (db, enrollment, lecture) = await SeedAsync("05:00");
        var access = new ClassroomAccessService(db, Student());
        var clock = NewClock();
        var heartbeat = new SaveVideoHeartbeatCommandHandler(db, access, clock);

        clock.Advance(TimeSpan.FromSeconds(30));
        await heartbeat.Handle(Beat(enrollment, lecture, 295, 2), default);

        var progress = await db.LectureWatchProgress.AsNoTracking().SingleAsync();
        Assert.Equal(295, progress.LastPositionSecond);
        Assert.Equal(2, progress.PlayedSeconds);
        Assert.Equal(295, (await db.Enrollments.AsNoTracking().SingleAsync()).LastWatchedSecond);
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            new CompleteLectureCommandHandler(db, access, TestCompletion.For(db)).Handle(Complete(enrollment, lecture), default).AsTask());
    }

    [Fact]
    public async Task PlayedSeconds_AreCappedAtTwiceTheRealTimeBetweenBeats()
    {
        var (db, enrollment, lecture) = await SeedAsync("10:00");
        var access = new ClassroomAccessService(db, Student());
        var clock = NewClock();
        var heartbeat = new SaveVideoHeartbeatCommandHandler(db, access, clock);
        async Task<int> Played() => (await db.LectureWatchProgress.AsNoTracking().SingleAsync()).PlayedSeconds;

        // First beat: nothing earlier to measure against, so a small allowance only.
        await heartbeat.Handle(Beat(enrollment, lecture, 600, 600), default);
        Assert.Equal(LectureWatchProgress.FirstBeatAllowanceSeconds, await Played());

        // A burst of beats one second apart, each claiming 600 s: 2 s credited per beat (2x speed at most).
        for (var i = 0; i < 5; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            await heartbeat.Handle(Beat(enrollment, lecture, 600, 600), default);
        }
        Assert.Equal(LectureWatchProgress.FirstBeatAllowanceSeconds + 10, await Played());

        // After a long gap a single beat still adds at most 120 s.
        clock.Advance(TimeSpan.FromHours(1));
        await heartbeat.Handle(Beat(enrollment, lecture, 600, 600), default);
        Assert.Equal(LectureWatchProgress.FirstBeatAllowanceSeconds + 10 + LectureWatchProgress.MaxCreditPerBeatSeconds, await Played());
    }

    [Fact]
    public async Task Rewatching_NeverCountsMoreThanTheLecture()
    {
        var (db, enrollment, lecture) = await SeedAsync("01:00");
        var access = new ClassroomAccessService(db, Student());
        var clock = NewClock();
        var heartbeat = new SaveVideoHeartbeatCommandHandler(db, access, clock);

        for (var i = 0; i < 6; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(30));
            await heartbeat.Handle(Beat(enrollment, lecture, 30, 30), default);
        }

        Assert.Equal(60, (await db.LectureWatchProgress.AsNoTracking().SingleAsync()).PlayedSeconds);
    }

    [Fact]
    public async Task ProgressIsKeptPerLecture()
    {
        var (db, enrollment, lecture) = await SeedAsync("05:00");
        var other = new CourseLecture(lecture.CourseSectionId, "L2", "د2", "05:00", 2, false);
        db.Add(other);
        await db.SaveChangesAsync();
        var access = new ClassroomAccessService(db, Student());
        var clock = NewClock();
        var heartbeat = new SaveVideoHeartbeatCommandHandler(db, access, clock);

        clock.Advance(TimeSpan.FromSeconds(30));
        await heartbeat.Handle(Beat(enrollment, lecture, 30, 30), default);
        clock.Advance(TimeSpan.FromSeconds(30));
        await heartbeat.Handle(Beat(enrollment, other, 30, 30), default);

        // Switching lectures used to drop the first lecture's evidence (one position on the enrollment).
        var rows = await db.LectureWatchProgress.AsNoTracking().ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Equal(30, r.PlayedSeconds));
    }

    [Fact]
    public async Task AnotherStudentsEnrollment_IsNotFound()
    {
        var (db, enrollment, lecture) = await SeedAsync("05:00");
        var heartbeat = new SaveVideoHeartbeatCommandHandler(db, new ClassroomAccessService(db, Student()), TestClock.New());

        await Assert.ThrowsAsync<NotFoundException>(() =>
            heartbeat.Handle(new SaveVideoHeartbeatCommand(enrollment.Id, lecture.Id, "intruder", 30, 30), default).AsTask());
        Assert.Empty(await db.LectureWatchProgress.AsNoTracking().ToListAsync());
    }

    [Fact]
    public async Task LectureWithoutAReadableDuration_IsExempt()
    {
        var (db, enrollment, lecture) = await SeedAsync("live");
        var access = new ClassroomAccessService(db, Student());

        var result = await new CompleteLectureCommandHandler(db, access, TestCompletion.For(db)).Handle(Complete(enrollment, lecture, 0), default);
        Assert.True(result.ProgressPercentage > 0);
    }

    /// <summary>
    /// A 47-second video typed as "1:00" asked for 48 seconds of playback: a student who watched it all could never finish.
    /// The length the player reports now sets the 80% when it is shorter than the typed one.
    /// </summary>
    [Fact]
    public async Task AWholeVideoShorterThanItsTypedDuration_CanBeCompleted()
    {
        var (db, enrollment, lecture) = await SeedAsync("1:00");
        var access = new ClassroomAccessService(db, Student());
        var clock = NewClock();
        clock.Advance(TimeSpan.FromSeconds(47));
        await new SaveVideoHeartbeatCommandHandler(db, access, clock).Handle(Beat(enrollment, lecture, 47, 40), default);
        var handler = new CompleteLectureCommandHandler(db, access, TestCompletion.For(db));

        // Without the player's length the typed minute still applies.
        await Assert.ThrowsAsync<BusinessRuleException>(() => handler.Handle(Complete(enrollment, lecture, 47), default).AsTask());

        var result = await handler.Handle(Complete(enrollment, lecture, 47) with { PlayerDurationSeconds = 47 }, default);
        Assert.True(result.ProgressPercentage > 0);
    }

    [Theory]
    [InlineData(60, 0, 60)]     // the player said nothing
    [InlineData(60, 47, 47)]    // the real video is shorter
    [InlineData(60, 90, 60)]    // a longer report never raises the bar
    [InlineData(600, 10, 540)]  // a forged tiny length: at most one rounded-up minute off
    [InlineData(600, 580, 580)] // a real video a little shorter than typed
    public void TheEffectiveDuration_IsTheShorterOne_ButAtMostAMinuteShorter(int typed, int player, int expected)
        => Assert.Equal(expected, CompleteLectureCommandHandler.EffectiveDurationSeconds(typed, player));

    [Theory]
    [InlineData("4:26", 266)]
    [InlineData("1:02:03", 3723)]
    [InlineData("0:00", null)]
    [InlineData("live", null)]
    public void DurationParsing(string formatted, int? seconds)
        => Assert.Equal(seconds, new CourseLecture(Guid.NewGuid(), "L", "د", formatted, 1, false).DurationSeconds());
}
