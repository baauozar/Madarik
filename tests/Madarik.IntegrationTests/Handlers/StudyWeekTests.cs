using Madarik.Application.Features.StudyWeek;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>
/// a study day is a UTC day with a completed lesson; the goal is 3 to 7 study days in the last seven
/// days ending today; "N days in a row" is the run ending today or yesterday.
/// </summary>
public sealed class StudyWeekTests
{
    private const string Sara = "sara";
    private static readonly DateTime Today = TestClock.NowUtc;

    private static async Task<(AppDbContext Db, Enrollment Enrollment, List<CourseLecture> Lessons)> SeedAsync(int lessons = 12)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"Week_{Guid.NewGuid():N}").Options);
        var category = new Category("Eng", "هندسة", "eng");
        var instructor = new InstructorProfile("Lina", "لينا", "T", "ل", "B", "ن", "B", "ن", null, "instructor");
        var course = new Course("C", "د", "c", "Valid description.", "وصف صالح للدورة.", 0m, "/t.jpg",
            "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, status: CourseStatus.Published);
        var section = new CourseSection(course.Id, "S", "ق", 1);
        var list = Enumerable.Range(1, lessons).Select(i => new CourseLecture(section.Id, $"L{i}", $"د{i}", "05:00", i)).ToList();
        var enrollment = new Enrollment(Sara, course.Id);
        db.AddRange(category, instructor, course, section, enrollment);
        db.AddRange(list);
        await db.SaveChangesAsync();
        return (db, enrollment, list);
    }

    /// <summary>A completion on a given day back from today (0 = today), with its time set as the interceptor would.</summary>
    private static void CompletedDaysAgo(AppDbContext db, Enrollment enrollment, CourseLecture lesson, int daysAgo)
    {
        var completion = new LectureCompletion(enrollment.Id, lesson.Id);
        completion.StampCreated(Today.AddDays(-daysAgo));
        db.LectureCompletions.Add(completion);
    }

    private static Task<StudyWeekDto> WeekAsync(AppDbContext db, string user = Sara)
        => new GetMyStudyWeekQueryHandler(db, TestUser.Student(user), TestClock.New()).Handle(new GetMyStudyWeekQuery(), default).AsTask();

    [Fact]
    public async Task AC12_3_ANewStudent_SeesTheDefaultGoal_AndNoRun()
    {
        var (db, _, _) = await SeedAsync();

        var week = await WeekAsync(db);

        Assert.Equal(3, week.GoalDays);
        Assert.Equal(0, week.StudyDays);
        Assert.Equal(0, week.DaysInARow);
        Assert.False(week.HasEverStudied);
        Assert.Equal(7, week.Days.Count);
        Assert.True(week.Days[^1].IsToday);
    }

    [Fact]
    public async Task AC12_2_TwoLessonsOnOneDay_AreOneStudyDay_AndTheWindowIsTheLastSevenDays()
    {
        var (db, enrollment, lessons) = await SeedAsync();
        CompletedDaysAgo(db, enrollment, lessons[0], 0);
        CompletedDaysAgo(db, enrollment, lessons[1], 0);
        CompletedDaysAgo(db, enrollment, lessons[2], 6);
        CompletedDaysAgo(db, enrollment, lessons[3], 7);   // outside the rolling window
        await db.SaveChangesAsync();

        var week = await WeekAsync(db);

        Assert.Equal(2, week.StudyDays);
        Assert.Equal([true, false, false, false, false, false, true], week.Days.Select(d => d.Studied));
        Assert.False(week.GoalReached);
        Assert.Equal(1, week.DaysToGoal);
    }

    [Fact]
    public async Task AC12_1_TheRun_CountsBackFromToday()
    {
        var (db, enrollment, lessons) = await SeedAsync();
        foreach (var daysAgo in new[] { 0, 1, 2, 4 })
            CompletedDaysAgo(db, enrollment, lessons[daysAgo], daysAgo);
        await db.SaveChangesAsync();

        var week = await WeekAsync(db);

        Assert.Equal(3, week.DaysInARow);
        Assert.True(week.StudiedToday);
        Assert.True(week.GoalReached);
    }

    [Fact]
    public async Task AC12_1_TodayNotYetStudied_KeepsYesterdaysRunAlive()
    {
        var (db, enrollment, lessons) = await SeedAsync();
        CompletedDaysAgo(db, enrollment, lessons[0], 1);
        CompletedDaysAgo(db, enrollment, lessons[1], 2);
        await db.SaveChangesAsync();

        var week = await WeekAsync(db);

        Assert.Equal(2, week.DaysInARow);
        Assert.False(week.StudiedToday);
    }

    [Fact]
    public async Task AC12_1_AMissedDay_EndsTheRun()
    {
        var (db, enrollment, lessons) = await SeedAsync();
        CompletedDaysAgo(db, enrollment, lessons[0], 2);
        CompletedDaysAgo(db, enrollment, lessons[1], 3);
        await db.SaveChangesAsync();

        var week = await WeekAsync(db);

        Assert.Equal(0, week.DaysInARow);
        Assert.True(week.HasEverStudied);
    }

    [Fact]
    public async Task AC12_4_ARefundedCourse_StopsCounting_AndAnotherStudentsLessonsNeverCount()
    {
        var (db, enrollment, lessons) = await SeedAsync();
        CompletedDaysAgo(db, enrollment, lessons[0], 0);
        await db.SaveChangesAsync();

        Assert.Equal(0, (await WeekAsync(db, "omar")).StudyDays);

        db.Enrollments.Remove(enrollment);   // a refund removes the enrollment (soft delete)
        await db.SaveChangesAsync();
        Assert.Equal(0, (await WeekAsync(db)).StudyDays);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(7, true)]
    [InlineData(8, false)]
    public void AC12_2_TheGoal_IsThreeToSevenStudyDays(int days, bool valid)
        => Assert.Equal(valid, new SetWeeklyGoalCommandValidator().Validate(new SetWeeklyGoalCommand(days)).IsValid);

    [Fact]
    public async Task AC12_2_ChangingTheGoal_AppliesAtOnce_AndOnlyToTheStudentsOwnRow()
    {
        var (db, _, _) = await SeedAsync();

        Assert.True(await new SetWeeklyGoalCommandHandler(db, TestUser.Student(Sara)).Handle(new SetWeeklyGoalCommand(5), default));
        Assert.True(await new SetWeeklyGoalCommandHandler(db, TestUser.Student(Sara)).Handle(new SetWeeklyGoalCommand(6), default));

        Assert.Equal(6, (await WeekAsync(db)).GoalDays);
        Assert.Equal(3, (await WeekAsync(db, "omar")).GoalDays);
        Assert.Equal(1, await db.StudyGoals.CountAsync());
    }

    [Fact]
    public void TheRun_StopsAtTheFirstGap()
    {
        var today = new DateOnly(2026, 12, 6);
        var studied = new HashSet<DateOnly> { today, today.AddDays(-1), today.AddDays(-3) };

        Assert.Equal(2, GetMyStudyWeekQueryHandler.RunEndingOn(studied, today));
    }
}
