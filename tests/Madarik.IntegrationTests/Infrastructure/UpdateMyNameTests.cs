using Madarik.Application.Features.Student;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Identity;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>Changing the name is one command with length validation, and it saves the account and the enrolments together.</summary>
public sealed class UpdateMyNameTests
{
    private static TestUser Student(string id) => new(id, AppRoles.Student) { DisplayName = id };

    [Fact]
    public async Task Rename_UpdatesAccountAndActiveEnrollments_ButNotIssuedCertificates()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using (var db = database.NewContext())
        {
            foreach (var id in new[] { "instructor-id", "student" })
                db.Users.Add(new ApplicationUser { Id = id, UserName = $"{id}@academy.test", Email = $"{id}@academy.test", FullNameEn = "Old", FullNameAr = "قديم" });
            var category = new Category("Engineering", "الهندسة", "engineering");
            var instructor = new InstructorProfile("I", "م", "T", "ل", "B", "ن", "B", "ن", "/i.jpg", "instructor-id");
            db.AddRange(category, instructor);
            Course NewCourse(string slug) => new("Course", "دورة " + slug, slug, "Valid description here.", "وصف صالح هنا.",
                10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published);
            var active = NewCourse("active");
            var finished = NewCourse("finished");
            var done = new Enrollment("student", finished.Id, "Old", "قديم");
            done.MarkCompleted(TestClock.NowUtc);
            db.AddRange(active, finished, new Enrollment("student", active.Id, "Old", "قديم"), done);
            await db.SaveChangesAsync();
        }

        await using (var db = database.NewContext())
        {
            var ok = await new UpdateMyNameCommandHandler(db, Student("student"), new UserProfileWriter(db))
                .Handle(new UpdateMyNameCommand("  New Name ", "اسم جديد"), default);
            Assert.True(ok);
        }

        await using (var db = database.NewContext())
        {
            var user = await db.Users.SingleAsync(u => u.Id == "student");
            Assert.Equal(("New Name", "اسم جديد"), (user.FullNameEn, user.FullNameAr));
            var names = await db.Enrollments.OrderBy(e => e.IsCompleted)
                .Select(e => e.StudentDisplayNameEn).ToListAsync();
            Assert.Equal(["New Name", "Old"], names);
        }
    }

    [Fact]
    public void Validator_RejectsEmptyAndOverlongNames()
    {
        var validator = new UpdateMyNameCommandValidator();
        Assert.False(validator.Validate(new UpdateMyNameCommand("", "اسم")).IsValid);
        Assert.False(validator.Validate(new UpdateMyNameCommand(new string('a', 151), "اسم")).IsValid);
        Assert.True(validator.Validate(new UpdateMyNameCommand("Name", "اسم")).IsValid);
    }
}
