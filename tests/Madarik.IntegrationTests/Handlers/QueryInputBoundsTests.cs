using Madarik.Application.Features.Admin;
using Madarik.Application.Features.Instructors.Queries.GetInstructorCourses;
using Xunit;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>Read queries that take ids from a page refuse an empty id and an oversized list before touching the database.</summary>
public sealed class QueryInputBoundsTests
{
    [Fact]
    public void InstructorCourses_RefusesAnEmptyProfileId()
    {
        var validator = new GetInstructorCoursesQueryValidator();
        Assert.False(validator.Validate(new GetInstructorCoursesQuery(Guid.Empty)).IsValid);
        Assert.True(validator.Validate(new GetInstructorCoursesQuery(Guid.NewGuid())).IsValid);
    }

    [Fact]
    public void UserDisplayNames_RefusesAMissingOrOversizedList()
    {
        var validator = new GetUserDisplayNamesQueryValidator();
        Assert.False(validator.Validate(new GetUserDisplayNamesQuery(null!)).IsValid);
        Assert.False(validator.Validate(new GetUserDisplayNamesQuery(
            Enumerable.Range(0, GetUserDisplayNamesQueryValidator.MaxIds + 1).Select(i => i.ToString()).ToList())).IsValid);
        Assert.True(validator.Validate(new GetUserDisplayNamesQuery(["a", "b"])).IsValid);
        Assert.True(validator.Validate(new GetUserDisplayNamesQuery([])).IsValid);
    }
}
