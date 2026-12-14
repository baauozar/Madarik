using System.Reflection;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// Removing the Instructor role leaves the profile and its courses in place. Ownership through the profile used to be
/// enough for the classroom checks (moderating the lounge, answering as the course's instructor), so a demoted account
/// kept those powers. The account's current roles decide now, never a role claim in an old cookie.
/// </summary>
public sealed class DemotedInstructorsLoseTheirCoursesTests
{
    private const string FormerInstructor = "former-instructor";

    private static async Task<(AppDbContext Db, Guid CourseId)> SeedAsync()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"Demoted_{Guid.NewGuid():N}").Options);
        var category = new Category("Engineering", "الهندسة", "engineering");
        var profile = new InstructorProfile("I", "م", "T", "ل", "B", "ن", "B", "ن", "/i.jpg", FormerInstructor);
        var course = new Course("Course", "دورة", "course", "Valid description here.", "وصف صالح هنا.",
            10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, profile.Id, false, 0, 60, CourseStatus.Published);
        db.AddRange(category, profile, course);
        await db.SaveChangesAsync();
        return (db, course.Id);
    }

    [Fact]
    public async Task AnOwnerWhoLostTheRole_CannotModerateOrActAsTheCoursesInstructor()
    {
        var (db, courseId) = await SeedAsync();
        // The cookie still says Instructor (issued before the role was removed); the account no longer has the role.
        var access = new ClassroomAccessService(db, TestUser.Instructor(FormerInstructor), RolesOf.Account());

        Assert.False(await access.CanModerateCourseAsync(FormerInstructor, courseId));
        Assert.False(await access.CanAccessClassroomAsync(FormerInstructor, courseId));
        await Assert.ThrowsAsync<NotFoundException>(() => access.EnsureCourseInstructorAsync(FormerInstructor, courseId));
    }

    [Fact]
    public async Task AnOwnerWhoStillHasTheRole_KeepsTheirCourse()
    {
        var (db, courseId) = await SeedAsync();
        var access = new ClassroomAccessService(db, TestUser.Instructor(FormerInstructor), RolesOf.Account(AppRoles.Instructor));

        Assert.True(await access.CanModerateCourseAsync(FormerInstructor, courseId));
        await access.EnsureCourseInstructorAsync(FormerInstructor, courseId);
    }

    /// <summary>
    /// F7: the lesson page computed "can moderate" from the profile's owner alone, so an owner who lost the role and is
    /// enrolled in the course still read the questions a moderator hid. It asks the shared rule now.
    /// </summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public async Task TheLessonPage_ShowsHiddenQuestions_OnlyWhileTheOwnerHoldsTheRole(bool stillInstructor, int expected)
    {
        var (db, courseId) = await SeedAsync();
        var section = new CourseSection(courseId, "S", "ق", 1);
        var lecture = new CourseLecture(section.Id, "L", "د", "05:00", 1);
        var enrollment = new Enrollment(FormerInstructor, "I", courseId);
        var visible = new LectureQuestion(lecture.Id, "student-1", "S", 0, "A question anyone can read.");
        var hidden = new LectureQuestion(lecture.Id, "student-2", "T", 0, "A question a moderator hid.");
        hidden.Hide();
        db.AddRange(section, lecture, enrollment, visible, hidden);
        await db.SaveChangesAsync();

        var user = TestUser.Instructor(FormerInstructor);
        var roles = stillInstructor ? RolesOf.Account(AppRoles.Instructor) : RolesOf.Account();
        var handler = new Madarik.Application.Features.Classroom.Queries.GetLectureEngagementBundleQueryHandler(
            db, user, new ClassroomAccessService(db, user, roles));

        var bundle = await handler.Handle(new Madarik.Application.Features.Classroom.Queries.GetLectureEngagementBundleQuery(
            enrollment.Id, lecture.Id, FormerInstructor), default);

        Assert.Equal(expected, bundle.Questions.Count);
    }

    /// <summary>An account store that answers role questions from a fixed list; every other call is unused here.</summary>
    public class RolesOf : DispatchProxy
    {
        private string[] _roles = [];

        public static IIdentityAccountAdminService Account(params string[] roles)
        {
            var proxy = Create<IIdentityAccountAdminService, RolesOf>();
            ((RolesOf)(object)proxy)._roles = roles;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod?.Name == nameof(IIdentityAccountAdminService.IsInRoleAsync)
                ? Task.FromResult(_roles.Contains((string)args![1]!))
                : throw new NotSupportedException(targetMethod?.Name);
    }
}
