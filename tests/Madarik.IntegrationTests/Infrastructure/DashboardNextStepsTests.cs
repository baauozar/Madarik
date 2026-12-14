using Madarik.Application.Features.Dashboards.Queries.GetInstructorDashboard;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Repositories;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// The overviews point at the next thing to do: the instructor's "Needs you" counts (projects waiting for review, open
/// questions) cover only their own courses and match the lists they link to; a student's course row names the next
/// lesson the classroom will open.
/// </summary>
public sealed class DashboardNextStepsTests
{
    private static Course NewCourse(string slug, Category category, InstructorProfile owner) => new(slug, slug, slug,
        "Valid description here.", "وصف صالح هنا.", 0m, "/t.jpg", "https://player.vimeo.com/video/67957799",
        category.Id, owner.Id, false, 0, 60, CourseStatus.Published);

    [Fact]
    public async Task NeedsYou_CountsPendingProjectsAndOpenQuestions_InTheInstructorsOwnCoursesOnly()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using (var db = database.NewContext())
        {
            db.Users.AddRange(
                new ApplicationUser { Id = "mine", UserName = "a@test", Email = "a@test" },
                new ApplicationUser { Id = "other", UserName = "b@test", Email = "b@test" },
                new ApplicationUser { Id = "s1", UserName = "s1@test", Email = "s1@test" },
                new ApplicationUser { Id = "s2", UserName = "s2@test", Email = "s2@test" });
            var category = new Category("Engineering", "الهندسة", "engineering");
            var me = new InstructorProfile("I", "م", "T", "ل", "B", "ن", "B", "ن", "/i.jpg", "mine");
            var them = new InstructorProfile("J", "ج", "T", "ل", "B", "ن", "B", "ن", "/j.jpg", "other");
            var myCourse = NewCourse("mine-course", category, me);
            var theirCourse = NewCourse("their-course", category, them);
            var mySection = new CourseSection(myCourse.Id, "S", "ق", 1);
            var theirSection = new CourseSection(theirCourse.Id, "S", "ق", 1);
            var myLesson = new CourseLecture(mySection.Id, "L", "د", "05:00", 1);
            var theirLesson = new CourseLecture(theirSection.Id, "L", "د", "05:00", 1);
            var e1 = new Enrollment("s1", myCourse.Id, "S1", "ط1");
            var e2 = new Enrollment("s2", myCourse.Id, "S2", "ط2");
            var e3 = new Enrollment("s1", theirCourse.Id, "S1", "ط1");
            db.AddRange(category, me, them, myCourse, theirCourse, mySection, theirSection, myLesson, theirLesson, e1, e2, e3);

            var reviewed = new ProjectSubmission(e2.Id, "s2", "S2", "https://github.com/s2/project", null);
            reviewed.Review(SubmissionStatus.Approved, "Good work.", TestClock.NowUtc);
            db.AddRange(
                new ProjectSubmission(e1.Id, "s1", "S1", "https://github.com/s1/project", null),     // waiting: counted
                reviewed,                                                                             // decided
                new ProjectSubmission(e3.Id, "s1", "S1", "https://github.com/s1/other", null));     // another instructor's

            var resolved = new LectureQuestion(myLesson.Id, "s1", "S1", 10, "Resolved question");
            resolved.MarkResolved();
            var hidden = new LectureQuestion(myLesson.Id, "s2", "S2", 20, "Hidden question");
            hidden.Hide();
            db.AddRange(
                new LectureQuestion(myLesson.Id, "s1", "S1", 5, "Open question"),                  // counted
                new LectureQuestion(myLesson.Id, "s2", "S2", 6, "Another open question"),          // counted
                resolved, hidden,
                new LectureQuestion(theirLesson.Id, "s1", "S1", 5, "Question to someone else"));
            await db.SaveChangesAsync();
        }

        using var services = new ServiceCollection().AddHybridCache().Services.BuildServiceProvider();
        await using var context = database.NewContext();
        var repository = new DashboardReadRepository(context, services.GetRequiredService<HybridCache>(), TestClock.New());

        var handler = new GetInstructorDashboardQueryHandler(repository);

        var dashboard = await handler.Handle(new GetInstructorDashboardQuery("mine", WithAttentionCounts: true), default);
        Assert.Equal((1, 2), (dashboard.PendingSubmissionsCount, dashboard.UnresolvedQuestionsCount));
        Assert.True(dashboard.NeedsAttention);

        // The other instructor pages share the query for the course list and do not pay for the two counts.
        var coursesPage = await handler.Handle(new GetInstructorDashboardQuery("mine"), default);
        Assert.Equal((0, 0), (coursesPage.PendingSubmissionsCount, coursesPage.UnresolvedQuestionsCount));

        var withoutProfile = await handler.Handle(new GetInstructorDashboardQuery("s1", WithAttentionCounts: true), default);
        Assert.Equal((0, 0), (withoutProfile.PendingSubmissionsCount, withoutProfile.UnresolvedQuestionsCount));
        Assert.False(withoutProfile.NeedsAttention);
    }

    [Fact]
    public async Task EachCourseRow_NamesTheFirstUnfinishedLessonInSyllabusOrder_AndStartHereIsTheLatestUnfinishedCourse()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid secondLessonOfFirstSection, firstLessonOfNewCourse;
        await using (var db = database.NewContext())
        {
            db.Users.AddRange(
                new ApplicationUser { Id = "teacher", UserName = "t@test", Email = "t@test" },
                new ApplicationUser { Id = "student", UserName = "s@test", Email = "s@test" });
            var category = new Category("Engineering", "الهندسة", "engineering");
            var teacher = new InstructorProfile("T", "م", "T", "ل", "B", "ن", "B", "ن", "/t.jpg", "teacher");
            var started = NewCourse("started", category, teacher);
            var fresh = NewCourse("fresh", category, teacher);
            var finished = NewCourse("finished", category, teacher);
            var empty = NewCourse("empty", category, teacher);

            // Added out of order: the next lesson follows section order, then lesson order, not insertion order.
            var startedLater = new CourseSection(started.Id, "Later", "لاحق", 2);
            var startedFirst = new CourseSection(started.Id, "First", "أول", 1);
            var later1 = new CourseLecture(startedLater.Id, "Later 1", "لاحق 1", "05:00", 1);
            var first2 = new CourseLecture(startedFirst.Id, "First 2", "أول 2", "05:00", 2);
            var first1 = new CourseLecture(startedFirst.Id, "First 1", "أول 1", "05:00", 1);
            var freshSection = new CourseSection(fresh.Id, "Intro", "مقدمة", 1);
            var fresh1 = new CourseLecture(freshSection.Id, "Welcome", "ترحيب", "05:00", 1);
            var finishedSection = new CourseSection(finished.Id, "Only", "وحيد", 1);
            var finished1 = new CourseLecture(finishedSection.Id, "Done", "منتهٍ", "05:00", 1);

            Enrollment At(Course course, int daysAgo)
            {
                var e = new Enrollment("student", course.Id, "Student", "طالب");
                e.StampCreated(TestClock.NowUtc.AddDays(-daysAgo));
                return e;
            }

            var inStarted = At(started, 3);
            var inFresh = At(fresh, 1);
            var inFinished = At(finished, 5);
            inFinished.MarkCompleted(TestClock.NowUtc);
            var inEmpty = At(empty, 0);

            db.AddRange(category, teacher, started, fresh, finished, empty,
                startedLater, startedFirst, later1, first2, first1, freshSection, fresh1, finishedSection, finished1,
                inStarted, inFresh, inFinished, inEmpty,
                new LectureCompletion(inStarted.Id, first1.Id),
                new LectureCompletion(inStarted.Id, later1.Id),
                new LectureCompletion(inFinished.Id, finished1.Id));
            await db.SaveChangesAsync();
            (secondLessonOfFirstSection, firstLessonOfNewCourse) = (first2.Id, fresh1.Id);
        }

        using var services = new ServiceCollection().AddHybridCache().Services.BuildServiceProvider();
        await using var context = database.NewContext();
        var dashboard = await new DashboardReadRepository(context, services.GetRequiredService<HybridCache>(), TestClock.New())
            .GetStudentDashboardAsync("student");

        var rows = dashboard.MyEnrollments.ToDictionary(e => e.CourseSlug);
        Assert.Equal((secondLessonOfFirstSection, "First 2", "أول 2"),
            (rows["started"].NextLessonId, rows["started"].NextLessonTitleEn, rows["started"].NextLessonTitleAr));
        Assert.Equal(firstLessonOfNewCourse, rows["fresh"].NextLessonId);
        Assert.Null(rows["finished"].NextLessonId);
        Assert.Null(rows["empty"].NextLessonId);

        // The newest enrolment ("empty") has nothing to watch, so "Start" offers the next newest unfinished course.
        Assert.Equal("fresh", dashboard.StartHere?.CourseSlug);
    }

    [Fact]
    public async Task AnotherStudentsCompletions_InTheSameCourse_DoNotMoveTheNextLesson()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid firstLesson;
        await using (var db = database.NewContext())
        {
            db.Users.AddRange(
                new ApplicationUser { Id = "teacher", UserName = "t@test", Email = "t@test" },
                new ApplicationUser { Id = "student", UserName = "s@test", Email = "s@test" },
                new ApplicationUser { Id = "classmate", UserName = "c@test", Email = "c@test" });
            var category = new Category("Engineering", "الهندسة", "engineering");
            var teacher = new InstructorProfile("T", "م", "T", "ل", "B", "ن", "B", "ن", "/t.jpg", "teacher");
            var course = NewCourse("shared", category, teacher);
            var section = new CourseSection(course.Id, "S", "ق", 1);
            var lesson1 = new CourseLecture(section.Id, "One", "واحد", "05:00", 1);
            var lesson2 = new CourseLecture(section.Id, "Two", "اثنان", "05:00", 2);
            var mine = new Enrollment("student", course.Id, "Student", "طالب");
            var theirs = new Enrollment("classmate", course.Id, "Classmate", "زميل");
            db.AddRange(category, teacher, course, section, lesson1, lesson2, mine, theirs,
                new LectureCompletion(theirs.Id, lesson1.Id),
                new LectureCompletion(theirs.Id, lesson2.Id));
            await db.SaveChangesAsync();
            firstLesson = lesson1.Id;
        }

        using var services = new ServiceCollection().AddHybridCache().Services.BuildServiceProvider();
        await using var context = database.NewContext();
        var dashboard = await new DashboardReadRepository(context, services.GetRequiredService<HybridCache>(), TestClock.New())
            .GetStudentDashboardAsync("student");

        Assert.Equal(firstLesson, Assert.Single(dashboard.MyEnrollments).NextLessonId);
    }
}
