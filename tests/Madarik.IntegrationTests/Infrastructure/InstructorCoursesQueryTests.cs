using Madarik.Application.Features.Instructors.Queries.GetInstructorCourses;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Madarik.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

public sealed class InstructorCoursesQueryTests
{
    [Fact]
    public async Task ReturnsOnlyThatInstructorsPublishedCourses()
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"InstructorCourses_{Guid.NewGuid():N}").Options);
        var category = new Category("Engineering", "الهندسة", "engineering");
        var mine = new InstructorProfile("A", "أ", "T", "ل", "B", "ن", "B", "ن", "/a.jpg", "owner-a");
        var other = new InstructorProfile("C", "ج", "T", "ل", "B", "ن", "B", "ن", "/c.jpg", "owner-c");
        Course NewCourse(string slug, Guid instructorId, CourseStatus status) =>
            new($"Course {slug}", $"دورة {slug}", slug, "Description of the course.", "وصف الدورة.",
                10m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructorId, false, 0, 60, status);
        var published = NewCourse("mine-published", mine.Id, CourseStatus.Published);
        db.AddRange(category, mine, other, published,
            NewCourse("mine-draft", mine.Id, CourseStatus.Draft),
            NewCourse("other-published", other.Id, CourseStatus.Published));
        await db.SaveChangesAsync();
        var cache = new ServiceCollection().AddHybridCache().Services.BuildServiceProvider().GetRequiredService<HybridCache>();
        var handler = new GetInstructorCoursesQueryHandler(new CourseReadRepository(db, cache));

        var cards = await handler.Handle(new GetInstructorCoursesQuery(mine.Id), CancellationToken.None);

        Assert.Equal(published.Id, Assert.Single(cards).Id);
    }
}
